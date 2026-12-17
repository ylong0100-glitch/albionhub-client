using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Network;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// Listens next to SAT's own handlers for the market window's order lists (sell orders op81, buy orders op82) and for
/// encrypted packets. From each order only the item, quality, market, side, price, amount, order id and expiry are
/// read; the order JSON also names the player who placed it, and that is never read or sent.
/// </summary>
internal sealed class MarketObserver : IPacketObserver
{
    private const long TicksAtUnixEpoch = 621355968000000000;
    private DateTime _lastMarketRequestUtc = DateTime.MinValue;

    /// <summary>Orders as upload rows (k = scan); set by the module.</summary>
    public Action<List<JsonObject>> Scans { get; set; }

    /// <summary>true: the market answer came encrypted after a request (this character's market data cannot be read).</summary>
    public Action<bool> EncryptionSeen { get; set; }

    public void OnRequest(short operationCode, IReadOnlyDictionary<byte, object> parameters)
    {
        if (operationCode == (short) OperationCodes.AuctionGetOffers || operationCode == (short) OperationCodes.AuctionGetRequests)
        {
            _lastMarketRequestUtc = DateTime.UtcNow;
        }
    }

    public void OnResponse(short operationCode, IReadOnlyDictionary<byte, object> parameters)
    {
        if (operationCode != (short) OperationCodes.AuctionGetOffers && operationCode != (short) OperationCodes.AuctionGetRequests)
        {
            return;
        }

        if (Scans == null || !parameters.TryGetValue(0, out var raw) || raw is not IEnumerable<string> orders)
        {
            return;
        }

        // copy now, read on a worker thread: the capture thread must not wait for JSON parsing
        var copy = orders.Take(2000).ToArray();
        var here = ClusterController.CurrentCluster?.Index ?? string.Empty;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _ = Task.Run(() =>
        {
            var rows = new List<JsonObject>();
            foreach (var json in copy)
            {
                var row = ReadOrder(json, here, now);
                if (row != null)
                {
                    rows.Add(row);
                }
            }

            if (rows.Count > 0)
            {
                EncryptionSeen?.Invoke(false);
                Scans?.Invoke(rows);
            }
        });
    }

    public void OnEvent(short eventCode, IReadOnlyDictionary<byte, object> parameters)
    {
    }

    public void OnEncrypted()
    {
        // as the Albion Data Project client decides it: encrypted packets within 3 seconds of asking the market
        if (DateTime.UtcNow - _lastMarketRequestUtc < TimeSpan.FromSeconds(3))
        {
            EncryptionSeen?.Invoke(true);
        }
    }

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

            // city markets leave LocationId empty (the market the player stands in); the Black Market names it
            var city = SiteMarket.Name(Str(e, "LocationId"), here);
            if (city.Length == 0)
            {
                return null;
            }

            var row = new JsonObject
            {
                ["k"] = "scan",
                ["item"] = item,
                ["q"] = (int) Math.Clamp(Num(e, "QualityLevel"), 1, 5),
                ["city"] = city,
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
