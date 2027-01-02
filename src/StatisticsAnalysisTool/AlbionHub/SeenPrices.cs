using Serilog;
using StatisticsAnalysisTool.Enumerations;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// The best prices the player has seen in the game's own market windows, kept on this computer only. What was looked up a
/// moment ago is what the crafting page, the item window and the price alerts calculate with, whatever the price service
/// knows. One entry for each server, item, quality, market and side: the best price, how many units are offered (wanted)
/// within 10 % of it, and when it was SEEN. No order ids and no names.
/// </summary>
internal sealed class SeenPrices
{
    /// <summary>Older looks are dropped.</summary>
    internal static readonly TimeSpan Keep = TimeSpan.FromDays(14);

    internal const int Most = 20000;

    /// <summary>A market whose name is not known: one list comes in several pages, and a later page's price is no new best price.</summary>
    private static readonly TimeSpan OneLook = TimeSpan.FromMinutes(2);

    /// <summary>`City`: a market's English name as the price service writes it, "" when the map was not known. `Request`: a buy order.</summary>
    internal sealed record Look(ServerLocation Server, string Item, int Quality, string City, bool Request, long Price, long Amount, DateTime At);

    private readonly record struct Key(ServerLocation Server, string Item, int Quality, string City, bool Request);

    private readonly Lock _lock = new();
    private readonly Dictionary<Key, Look> _looks = [];
    private readonly Dictionary<string, HashSet<Key>> _ofItem = new(StringComparer.Ordinal);
    private readonly string _path;
    private bool _saving;

    /// <summary>These items have a new price (raised on the thread that read the market page).</summary>
    public event Action<IReadOnlyCollection<string>> Changed;

    /// <param name="path">The file it is kept in; null: in memory only (tests).</param>
    public SeenPrices(string path = null)
    {
        _path = path;
    }

    /// <summary>Market orders as MarketObserver read them; `city` stands in for rows without a market of their own.</summary>
    public void Add(IReadOnlyCollection<JsonObject> rows, ServerLocation server, string city = "")
    {
        var items = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in rows.GroupBy(r => (Item: Text(r, "item"), Quality: (int) Number(r, "q"), City: Text(r, "city") is { Length: > 0 } own ? own : city ?? string.Empty, Side: Text(r, "side"))))
        {
            var (item, quality, place, side) = group.Key;
            var request = side == "request";
            var orders = group.Select(r => (Price: Number(r, "price"), Amount: Number(r, "amount"))).Where(o => o.Price > 0).ToList();
            if (item.Length == 0 || quality is < 1 or > 5 || (!request && side != "offer") || orders.Count == 0)
            {
                continue;
            }

            var best = request ? orders.Max(o => o.Price) : orders.Min(o => o.Price);
            var amount = orders.Where(o => request ? o.Price >= best * 0.9 : o.Price <= best * 1.1).Sum(o => Math.Max(1, o.Amount));
            var at = DateTimeOffset.FromUnixTimeMilliseconds(group.Max(r => Number(r, "at"))).UtcDateTime;
            if (Put(new Look(server, item, quality, place, request, best, amount, at)))
            {
                items.Add(item);
            }
        }

        if (items.Count == 0)
        {
            return;
        }

        SaveSoon();
        Changed?.Invoke(items);
    }

    /// <summary>The looks at one item, each market, quality and side at most once.</summary>
    public IReadOnlyList<Look> Of(string item, ServerLocation server)
    {
        var since = DateTime.UtcNow - Keep;
        lock (_lock)
        {
            return item != null && _ofItem.TryGetValue(item, out var keys)
                ? keys.Where(k => k.Server == server).Select(k => _looks[k]).Where(l => l.At >= since).ToList()
                : [];
        }
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _looks.Count;
            }
        }
    }

    private bool Put(Look look)
    {
        lock (_lock)
        {
            var key = new Key(look.Server, look.Item, look.Quality, look.City, look.Request);
            if (_looks.TryGetValue(key, out var had))
            {
                var worse = look.Request ? look.Price < had.Price : look.Price > had.Price;
                if (look.At < had.At || (look.City.Length == 0 && worse && look.At - had.At < OneLook))
                {
                    return false;
                }
            }

            _looks[key] = look;
            if (!_ofItem.TryGetValue(look.Item, out var keys))
            {
                _ofItem[look.Item] = keys = [];
            }

            keys.Add(key);
            if (_looks.Count > Most)
            {
                // the oldest tenth goes
                foreach (var old in _looks.OrderBy(l => l.Value.At).Take(Most / 10).Select(l => l.Key).ToList())
                {
                    _looks.Remove(old);
                    if (_ofItem.TryGetValue(old.Item, out var left) && left.Remove(old) && left.Count == 0)
                    {
                        _ofItem.Remove(old.Item);
                    }
                }
            }

            return true;
        }
    }

    private sealed record Row(int S, string I, int Q, string C, bool R, long P, long N, long T);

    public void Load()
    {
        if (_path == null || !File.Exists(_path))
        {
            return;
        }

        try
        {
            var since = DateTime.UtcNow - Keep;
            foreach (var r in JsonSerializer.Deserialize<List<Row>>(File.ReadAllText(_path)) ?? [])
            {
                var at = DateTimeOffset.FromUnixTimeMilliseconds(r.T).UtcDateTime;
                if (!string.IsNullOrEmpty(r.I) && r.P > 0 && at >= since && at <= DateTime.UtcNow.AddMinutes(5))
                {
                    Put(new Look((ServerLocation) r.S, r.I, r.Q, r.C ?? string.Empty, r.R, r.P, r.N, at));
                }
            }
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub: the prices seen could not be read");
        }
    }

    public void Save()
    {
        if (_path == null)
        {
            return;
        }

        List<Row> rows;
        var since = DateTime.UtcNow - Keep;
        lock (_lock)
        {
            _saving = false;
            rows = _looks.Values.Where(l => l.At >= since)
                .Select(l => new Row((int) l.Server, l.Item, l.Quality, l.City, l.Request, l.Price, l.Amount, new DateTimeOffset(l.At, TimeSpan.Zero).ToUnixTimeMilliseconds())).ToList();
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(rows));
            File.Move(_path + ".tmp", _path, true);
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub: the prices seen could not be saved");
        }
    }

    /// <summary>At most once a minute, however many pages come.</summary>
    private void SaveSoon()
    {
        lock (_lock)
        {
            if (_saving || _path == null)
            {
                return;
            }

            _saving = true;
        }

        _ = Task.Delay(TimeSpan.FromMinutes(1)).ContinueWith(_ => Save(), TaskScheduler.Default);
    }

    private static string Text(JsonObject r, string name) => r[name] is JsonValue v && v.TryGetValue(out string s) ? s ?? string.Empty : string.Empty;

    private static long Number(JsonObject r, string name)
    {
        if (r[name] is not JsonValue v)
        {
            return 0;
        }

        return v.TryGetValue(out long l) ? l : v.TryGetValue(out int i) ? i : 0;
    }
}
