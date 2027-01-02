using Serilog;
using StatisticsAnalysisTool.Network;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// Listens next to SAT's own handlers for the market window's order lists (sell orders op81, buy orders op82), for the map
/// the player enters and for encrypted answers. From each order only the item, quality, market, side, price, amount, order
/// id and expiry are read; the order JSON also names the player who placed it, and that is never read or sent.
/// </summary>
internal sealed class MarketObserver : IPacketObserver
{
    private const long TicksAtUnixEpoch = 621355968000000000;

    /// <summary>The game sends a list in pages of this many orders.</summary>
    internal const int FullPage = 50;

    private readonly Lock _lock = new();
    private readonly Dictionary<short, Listing> _listings = [];
    private Task _reading = Task.CompletedTask;
    private DateTime _lastMarketRequestUtc = DateTime.MinValue;
    private string _map = string.Empty;

    /// <summary>A page of orders as it was read (upload rows, k = scan); set by the module.</summary>
    public Action<List<JsonObject>> Seen { get; set; }

    /// <summary>The rows to send for it: with a later page the best orders of the pages before go along.</summary>
    public Action<List<JsonObject>> Scans { get; set; }

    /// <summary>Orders of a market the site keeps no prices for, or of an unknown map, and the map's id: for this computer only.</summary>
    public Action<List<JsonObject>, string> Elsewhere { get; set; }

    /// <summary>true: the market answer came encrypted (this character's market data cannot be read).</summary>
    public Action<bool> EncryptionSeen { get; set; }

    /// <summary>
    /// The market the player stands in, for the page: a market's name, "" on any other map, null while no map was seen yet.
    /// The bool: orders were read there that cannot be used, because the map is unknown or no market of the site.
    /// </summary>
    public Action<string, bool> Place { get; set; }

    /// <summary>The list the player looks at: the orders of the pages seen so far.</summary>
    private sealed class Listing
    {
        public DateTime LastUtc { get; set; }
        public long LastPrice { get; set; }
        public bool LastFull { get; set; }
        public Dictionary<long, JsonObject> Orders { get; } = [];
    }

    public void OnRequest(short operationCode, IReadOnlyDictionary<byte, object> parameters)
    {
        if (IsMarket(operationCode))
        {
            lock (_lock)
            {
                _lastMarketRequestUtc = DateTime.UtcNow;
            }
        }
    }

    public void OnResponse(short operationCode, IReadOnlyDictionary<byte, object> parameters)
    {
        // the map: Join names it on arrival (8), ChangeCluster when the way there opens (0)
        if (operationCode is (short) OperationCodes.Join or (short) OperationCodes.ChangeCluster)
        {
            if (parameters.TryGetValue((byte) (operationCode == (short) OperationCodes.Join ? 8 : 0), out var map) && map is string { Length: > 0 } index)
            {
                Arrived(index);
            }

            return;
        }

        if (!IsMarket(operationCode) || !parameters.TryGetValue(0, out var raw) || raw is not IEnumerable<string> orders)
        {
            return;
        }

        // copy now, read on a worker thread, one page after the other: the capture thread must not wait for JSON parsing
        var copy = orders.Take(2000).ToArray();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_lock)
        {
            var here = _map;
            _reading = _reading.ContinueWith(_ => Read(operationCode, copy, here, now), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    /// <summary>Done when every page received so far has been read (tests).</summary>
    internal Task WhenRead()
    {
        lock (_lock)
        {
            return _reading;
        }
    }

    private void Read(short operationCode, string[] orders, string here, long now)
    {
        try
        {
            var page = orders.Select(o => ReadOrder(o, here, now)).Where(r => r != null).ToList();
            if (page.Count == 0)
            {
                return;
            }

            EncryptionSeen?.Invoke(false);
            var placed = page.Where(r => r["city"].GetValue<string>().Length > 0).ToList();
            Seen?.Invoke(page);
            if (placed.Count < page.Count)
            {
                Place?.Invoke(here.Length == 0 ? null : string.Empty, true);
                Elsewhere?.Invoke(page.Where(r => r["city"].GetValue<string>().Length == 0).ToList(), here);
            }

            if (placed.Count > 0 && ToSend(operationCode, placed, orders.Length >= FullPage) is { Count: > 0 } rows)
            {
                Scans?.Invoke(rows);
            }
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub could not read a market page");
        }
    }

    /// <summary>
    /// The window shows the best price first and 50 orders a page. A later page goes on where the full page before it ended,
    /// so its first price is not the market's best one: the site would take it for the new lowest price. Of an item that
    /// stood on an earlier page only orders near its best price are sent again, and only when the page has more of them (the
    /// site counts the units within 10 % of the best). A page sorted in some other way is left out: the best price may stand
    /// on a page the player never opens.
    /// </summary>
    private List<JsonObject> ToSend(short operationCode, List<JsonObject> page, bool full)
    {
        lock (_lock)
        {
            var offers = page[0]["side"].GetValue<string>() == "offer";
            long first = Price(page[0]), last = Price(page[^1]);
            if (!BestFirst(page, offers))
            {
                _listings.Remove(operationCode);
                return full ? null : page;
            }

            var listing = _listings.GetValueOrDefault(operationCode);
            var further = listing is { LastFull: true } && DateTime.UtcNow - listing.LastUtc < TimeSpan.FromMinutes(10)
                                                        && (offers ? first >= listing.LastPrice : first <= listing.LastPrice);
            if (!further)
            {
                listing = _listings[operationCode] = new Listing();
            }

            listing.LastUtc = DateTime.UtcNow;
            listing.LastPrice = last;
            listing.LastFull = full;
            var before = listing.Orders.Values.ToLookup(r => Key(r));
            foreach (var r in page)
            {
                listing.Orders[r["id"].GetValue<long>()] = r;
            }

            if (!further)
            {
                return page;
            }

            var send = new List<JsonObject>();
            foreach (var orders in page.GroupBy(r => Key(r)))
            {
                if (!before.Contains(orders.Key))
                {
                    send.AddRange(orders);
                    continue;
                }

                var all = before[orders.Key].ToList();
                var best = offers ? all.Min(r => Price(r)) : all.Max(r => Price(r));
                bool Near(JsonObject r) => offers ? Price(r) <= best * 1.1 : Price(r) >= best * 0.9;
                if (orders.Any(Near))
                {
                    send.AddRange(all.Concat(orders).DistinctBy(r => r["id"].GetValue<long>()).Where(Near));
                }
            }

            return send;
        }
    }

    private static string Key(JsonObject r) => $"{r["item"]}|{r["city"]}|{r["q"]}";

    private static long Price(JsonObject r) => r["price"].GetValue<long>();

    /// <summary>Cheapest sell order first, highest buy order first: how the window opens.</summary>
    private static bool BestFirst(List<JsonObject> rows, bool offers)
    {
        for (var i = 1; i < rows.Count; i++)
        {
            var step = Price(rows[i]) - Price(rows[i - 1]);
            if (offers ? step < 0 : step > 0)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsMarket(short code) => code is (short) OperationCodes.AuctionGetOffers or (short) OperationCodes.AuctionGetRequests;

    private void Arrived(string index)
    {
        lock (_lock)
        {
            if (index == _map)
            {
                return;
            }

            _map = index;
            _listings.Clear();
        }

        Place?.Invoke(SiteMarket.Name(index), false);
    }

    /// <summary>
    /// The page listens from now on: tell it the map seen so far. `known` is the map SAT knows of, for the case that this
    /// observer has seen none.
    /// </summary>
    internal void Announce(string known)
    {
        string map;
        lock (_lock)
        {
            map = _map;
        }

        if (map.Length > 0)
        {
            Place?.Invoke(SiteMarket.Name(map), false);
        }
        else if (!string.IsNullOrEmpty(known))
        {
            Arrived(known);
        }
    }

    public void OnEvent(short eventCode, IReadOnlyDictionary<byte, object> parameters)
    {
    }

    public void OnEncrypted()
    {
        // an encrypted answer within 3 seconds of asking the market (as the Albion Data Project client decides it), or while
        // the player stands in a market: the question itself may be encrypted too
        lock (_lock)
        {
            if (DateTime.UtcNow - _lastMarketRequestUtc >= TimeSpan.FromSeconds(3) && SiteMarket.Name(_map).Length == 0)
            {
                return;
            }
        }

        EncryptionSeen?.Invoke(true);
    }

    /// <summary>One order as an upload row; "city" is empty when its market is not known (or none of the site's).</summary>
    private static JsonObject ReadOrder(string json, string here, long now)
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var e = doc.RootElement;
            var item = Str(e, "ItemTypeId");
            var side = Str(e, "AuctionType")?.ToLowerInvariant();
            var internalPrice = Num(e, "UnitPriceSilver");
            if (string.IsNullOrEmpty(item) || (side != "offer" && side != "request") || internalPrice <= 0)
            {
                return null;
            }

            var enchant = Num(e, "EnchantmentLevel");
            if (enchant is > 0 and <= 4 && !item.Contains('@'))
            {
                item = $"{item}@{enchant}";
            }

            var row = new JsonObject
            {
                ["k"] = "scan",
                ["item"] = item,
                ["q"] = (int) Math.Clamp(Num(e, "QualityLevel"), 1, 5),
                // city markets leave LocationId empty (the market the player stands in); the Black Market names it
                ["city"] = SiteMarket.Name(Str(e, "LocationId"), here),
                ["side"] = side,
                ["price"] = (long) Math.Round(internalPrice / 10000.0),
                ["amount"] = Num(e, "Amount"),
                ["at"] = now,
                ["id"] = Num(e, "Id"),
            };
            var expires = Str(e, "Expires");
            if (DateTime.TryParse(expires, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var exp))
            {
                row["exp"] = (exp.Ticks - TicksAtUnixEpoch) / 10000;
            }

            return row;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Str(JsonElement e, string name)
    {
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static long Num(JsonElement e, string name)
    {
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
    }
}
