using Serilog;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// The market prices of the crafting page, the item window and the price alerts. On the Asia server they come from
/// albionhub.cn, which has those of the public price service and the ones players share; the service itself is asked when the
/// site does not answer, and for the other servers. What the player has seen in the game is laid on top: the newer of the
/// two counts. Only the ids of the items are sent.
/// </summary>
internal static class MarketPrices
{
    /// <summary>What an item of quality 普通 sold for in one market in the last 15 days, and how many a day.</summary>
    internal sealed record Usual(decimal Average, decimal Low, decimal High, decimal PerDay);

    /// <summary>A grown animal raised by oneself: the feed and the share of the young animal that does not come back.</summary>
    internal sealed record Raised(decimal Plain, decimal Nurtured);

    internal sealed class Answer
    {
        public List<MarketResponse> Rows { get; init; } = [];

        /// <summary>By the market's English name.</summary>
        public Dictionary<string, Usual> Usual { get; init; } = new(StringComparer.OrdinalIgnoreCase);

        public Raised Raised { get; init; }

        /// <summary>Neither the site nor the price service answered.</summary>
        public bool Failed { get; init; }
    }

    /// <summary>So many items go into one question.</summary>
    internal const int AtOnce = 40;

    /// <summary>An answer is used again this long (the price alerts ask every 25 seconds).</summary>
    private static readonly TimeSpan Keep = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan KeepWhenAskedAgain = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SiteTimeout = TimeSpan.FromSeconds(8);

    private static readonly Lock Gate = new();
    private static readonly Dictionary<(ServerLocation Server, string Item), (DateTime At, Task<Answer> Ask)> Asked = [];

    /// <summary>Asks the site (tests replace it). null: no answer.</summary>
    internal static Func<IReadOnlyCollection<string>, CancellationToken, Task<JsonNode>> Site { get; set; } = AlbionHubModule.PricesAsync;

    /// <summary>The price rows of one item, the player's own looks included; empty when nothing is known.</summary>
    public static async Task<List<MarketResponse>> RowsAsync(string item)
    {
        if (string.IsNullOrEmpty(item))
        {
            return [];
        }

        return (await OfAsync([item]).ConfigureAwait(false)).TryGetValue(item, out var answer) ? answer.Rows : [];
    }

    /// <param name="items">Ids as the market has them (T5_BAG@2).</param>
    /// <param name="again">The player pressed 「更新价格」: answers older than a few seconds are asked for again.</param>
    public static async Task<Dictionary<string, Answer>> OfAsync(IEnumerable<string> items, bool again = false)
    {
        var server = PriceServer.Current;
        var ids = items.Where(i => !string.IsNullOrEmpty(i)).Distinct(StringComparer.Ordinal).ToArray();
        var asks = new Dictionary<string, Task<Answer>>(StringComparer.Ordinal);
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            var missing = ids.Where(i => !Asked.TryGetValue((server, i), out var had) || now - had.At > (again ? KeepWhenAskedAgain : Keep) || IsFailed(had.Ask)).ToArray();
            foreach (var part in missing.Chunk(AtOnce))
            {
                var all = Task.Run(() => AskAsync(server, part));
                foreach (var item in part)
                {
                    Asked[(server, item)] = (now, all.ContinueWith(t => t.Result.GetValueOrDefault(item) ?? new Answer(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default));
                }
            }

            foreach (var item in ids)
            {
                asks[item] = Asked[(server, item)].Ask;
            }

            if (Asked.Count > 2000)
            {
                foreach (var old in Asked.Where(a => now - a.Value.At > Keep).Select(a => a.Key).ToList())
                {
                    Asked.Remove(old);
                }
            }
        }

        var answers = new Dictionary<string, Answer>(StringComparer.Ordinal);
        foreach (var (item, ask) in asks)
        {
            answers[item] = WithLooks(await ask.ConfigureAwait(false), AlbionHubModule.Looks.Of(item, server));
        }

        return answers;
    }

    private static bool IsFailed(Task<Answer> ask) => ask.IsFaulted || (ask.IsCompletedSuccessfully && ask.Result.Failed);

    /// <summary>Never throws: without an answer every item comes back as Failed.</summary>
    private static async Task<Dictionary<string, Answer>> AskAsync(ServerLocation server, string[] items)
    {
        try
        {
            if (server == ServerLocation.Asia)
            {
                using var timeout = new CancellationTokenSource(SiteTimeout);
                if (Read(await Site(items, timeout.Token).ConfigureAwait(false)) is { } site)
                {
                    return site;
                }
            }
        }
        catch (Exception e)
        {
            Log.Warning("AlbionHub: no prices from the site ({Message})", e.Message);
        }

        try
        {
            if (await ApiController.GetPublicPricesAsync(string.Join(',', items)).ConfigureAwait(false) is { } rows)
            {
                return rows.Where(r => !string.IsNullOrEmpty(r?.ItemTypeId)).GroupBy(r => r.ItemTypeId).ToDictionary(g => g.Key, g => new Answer { Rows = g.ToList() }, StringComparer.Ordinal);
            }
        }
        catch (Exception e)
        {
            Log.Warning("AlbionHub: no prices from the price service ({Message})", e.Message);
        }

        return items.ToDictionary(i => i, _ => new Answer { Failed = true }, StringComparer.Ordinal);
    }

    /// <summary>
    /// The site's answer: { items: { id: { p: [[city, quality, sell, sellAt, buy, buyAt, dearest sell, at, lowest buy, at] …],
    /// u: { city: [average, low, high, a day] }, r: [plain, nurtured] } } }, times in milliseconds, 0 = none; the last four may be
    /// missing. null when it is something else (an error page).
    /// </summary>
    internal static Dictionary<string, Answer> Read(JsonNode body)
    {
        if (body is not JsonObject o || o["items"] is not JsonObject items)
        {
            return null;
        }

        var answers = new Dictionary<string, Answer>(StringComparer.Ordinal);
        foreach (var (item, value) in items)
        {
            if (value is not JsonObject v)
            {
                continue;
            }

            var usual = new Dictionary<string, Usual>(StringComparer.OrdinalIgnoreCase);
            foreach (var (city, u) in v["u"] as JsonObject ?? new JsonObject())
            {
                if (u is JsonArray { Count: >= 4 } a && Number(a[0]) > 0m)
                {
                    usual[city] = new Usual(Number(a[0]), Number(a[1]), Number(a[2]), Number(a[3]));
                }
            }

            answers[item] = new Answer
            {
                Rows = (v["p"] as JsonArray ?? new JsonArray()).OfType<JsonArray>().Where(a => a.Count >= 6).Select(a => Row(item, a)).ToList(),
                Usual = usual,
                Raised = v["r"] is JsonArray { Count: >= 2 } r && Number(r[0]) > 0m ? new Raised(Number(r[0]), Number(r[1])) : null
            };
        }

        return answers;
    }

    private static MarketResponse Row(string item, JsonArray a) => new()
    {
        ItemTypeId = item,
        City = a[0] is JsonValue c && c.TryGetValue(out string city) ? city : string.Empty,
        QualityLevel = (int) Number(a[1]),
        SellPriceMin = (ulong) Number(a[2]),
        SellPriceMinDate = Time(a[3]),
        BuyPriceMax = (ulong) Number(a[4]),
        BuyPriceMaxDate = Time(a[5]),
        SellPriceMax = a.Count > 7 ? (ulong) Number(a[6]) : 0,
        SellPriceMaxDate = a.Count > 7 ? Time(a[7]) : DateTime.MinValue,
        BuyPriceMin = a.Count > 9 ? (ulong) Number(a[8]) : 0,
        BuyPriceMinDate = a.Count > 9 ? Time(a[9]) : DateTime.MinValue
    };

    private static decimal Number(JsonNode node) => node is JsonValue v && v.TryGetValue(out double d) && double.IsFinite(d) && d is > 0 and < 1e15 ? (decimal) d : 0m;

    private static DateTime Time(JsonNode node) => Number(node) is > 0m and < 4e12m and var ms ? DateTimeOffset.FromUnixTimeMilliseconds((long) ms).UtcDateTime : DateTime.MinValue;

    /// <summary>The player's own looks over the rows, side by side the newer one. The answer itself stays as it is (it is kept and used again).</summary>
    internal static Answer WithLooks(Answer answer, IReadOnlyCollection<SeenPrices.Look> looks)
    {
        if (looks.Count == 0)
        {
            return answer;
        }

        var rows = answer.Rows.Select(Copy).ToList();
        foreach (var look in looks)
        {
            var row = rows.FirstOrDefault(r => r.QualityLevel == look.Quality && string.Equals(r.City, look.City, StringComparison.OrdinalIgnoreCase));
            if (row == null)
            {
                rows.Add(row = new MarketResponse { ItemTypeId = look.Item, City = look.City, QualityLevel = look.Quality });
            }

            if (look.Request)
            {
                if (row.BuyPriceMax == 0 || look.At >= row.BuyPriceMaxDate)
                {
                    row.BuyPriceMax = (ulong) look.Price;
                    row.BuyPriceMaxDate = look.At;
                    row.IsBuySeenHere = true;
                }
            }
            else if (row.SellPriceMin == 0 || look.At >= row.SellPriceMinDate)
            {
                row.SellPriceMin = (ulong) look.Price;
                row.SellPriceMinDate = look.At;
                row.IsSellSeenHere = true;
            }
        }

        return new Answer { Rows = rows, Usual = answer.Usual, Raised = answer.Raised, Failed = answer.Failed };
    }

    private static MarketResponse Copy(MarketResponse r) => new()
    {
        ItemTypeId = r.ItemTypeId,
        City = r.City,
        QualityLevel = r.QualityLevel,
        SellPriceMin = r.SellPriceMin,
        SellPriceMinDate = r.SellPriceMinDate,
        SellPriceMax = r.SellPriceMax,
        SellPriceMaxDate = r.SellPriceMaxDate,
        BuyPriceMin = r.BuyPriceMin,
        BuyPriceMinDate = r.BuyPriceMinDate,
        BuyPriceMax = r.BuyPriceMax,
        BuyPriceMaxDate = r.BuyPriceMaxDate
    };
}
