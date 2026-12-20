using Serilog;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.DamageMeter;
using StatisticsAnalysisTool.Dungeon;
using StatisticsAnalysisTool.Dungeon.Models;
using StatisticsAnalysisTool.Gathering;
using StatisticsAnalysisTool.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using StatValue = StatisticsAnalysisTool.Enumerations.ValueType;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// 我的数据 on albionhub.cn: the player's own play numbers, summed by hour and by kind of content (fame, silver, fame
/// credits, might, favor, faction points and standing, repair costs, loot value, kills, deaths, chests), plus the
/// dungeon runs, the fights (this player's own damage and healing) and what was gathered on each map. Nothing about
/// other players is taken: no names, only how many were in the party. Sent every 5 minutes as one gzipped batch per
/// character; a batch that could not be sent goes again with the same id (the site counts a batch once).
/// </summary>
public sealed class PlayStats
{
    private static readonly string[] Sums = ["fame", "silver", "credits", "might", "favor", "fpoints", "standing", "repair", "loot", "mobs", "kills", "deaths", "chests"];
    private const int MaxHours = 3000;
    private const int MaxItems = 500;
    internal static TimeSpan Every { get; set; } = TimeSpan.FromMinutes(5);

    private readonly AlbionHubApi _api;
    private readonly AlbionHubSettings _settings;
    private readonly AlbionHubStatus _status;
    private readonly object _lock = new();
    private readonly Dictionary<string, Pending> _byChar = new();
    private Batch _retry;
    private CancellationTokenSource _cts;

    private sealed class Pending(UploadQueue.CharInfo who)
    {
        public UploadQueue.CharInfo Char { get; } = who;
        public Dictionary<(long Hour, string Content), double[]> Hours { get; } = new();
        public Dictionary<(long Hour, string Item, string Map, bool Fish), double[]> Gather { get; } = new();
        public List<JsonObject> Runs { get; } = new();
        public List<JsonObject> Fights { get; } = new();
        public bool Empty => Hours.Count == 0 && Gather.Count == 0 && Runs.Count == 0 && Fights.Count == 0;
    }

    private sealed record Batch(byte[] Body, int Rows);

    /// <summary>Linked, 上传我的游戏数据 on, the site takes them, and the game talks to the Asia server.</summary>
    public Func<bool> Allowed { get; init; } = () => false;

    public Func<UploadQueue.CharInfo> Who { get; init; } = () => null;

    /// <summary>The local player's object id in the current map (the fight's participant that is this player).</summary>
    public Func<long?> LocalObjectId { get; init; } = () => null;

    /// <summary>Called when the site rejects the token.</summary>
    public Action Unlinked { get; init; }

    public PlayStats(AlbionHubApi api, AlbionHubSettings settings, AlbionHubStatus status)
    {
        _api = api;
        _settings = settings;
        _status = status;
    }

    private static long Ms(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    private static long HourOf(DateTime utc) => Ms(utc) / 3_600_000 * 3_600_000;

    private static bool Usable(double v) => !double.IsNaN(v) && !double.IsInfinity(v) && v > 0;

    private bool Take(out UploadQueue.CharInfo who)
    {
        who = null;
        try
        {
            if (!Allowed())
            {
                return false;
            }

            who = Who();
            return who != null && !string.IsNullOrEmpty(who.Id);
        }
        catch
        {
            return false;
        }
    }

    private Pending PendingOf(UploadQueue.CharInfo who)
    {
        if (!_byChar.TryGetValue(who.Id, out var p))
        {
            _byChar[who.Id] = p = new Pending(who);
        }

        return p;
    }

    /// <summary>A dashboard value (StatisticController): fame, silver … into the hour and content it happened in.</summary>
    public void OnEntry(StatisticEntry e)
    {
        try
        {
            if (e == null)
            {
                return;
            }

            var i = e.ValueType switch
            {
                StatValue.Fame => 0,
                StatValue.Silver => 1,
                StatValue.ReSpec => 2,
                StatValue.Might => 3,
                StatValue.Favor => 4,
                StatValue.FactionPoints => 5,
                StatValue.FactionStanding => 6,
                StatValue.RepairCosts => 7,
                StatValue.LootValue => 8,
                StatValue.MobKill => 9,
                StatValue.PlayerKill => 10,
                StatValue.PlayerDeath => 11,
                StatValue.LootedChest => 12,
                _ => -1,
            };
            var v = i >= 9 ? 1 : e.Value;
            if (i < 0 || !Usable(v) || !Take(out var who))
            {
                return;
            }

            var key = (HourOf(e.OccurredAtUtc), DashboardContentTypeResolver.Resolve(e.MapType, e.DungeonMode, e.ClusterMode).ToString());
            lock (_lock)
            {
                var p = PendingOf(who);
                if (!p.Hours.TryGetValue(key, out var row))
                {
                    if (p.Hours.Count >= MaxHours)
                    {
                        return;
                    }

                    p.Hours[key] = row = new double[Sums.Length];
                }

                row[i] += v;
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "AlbionHub play stats: entry");
        }
    }

    /// <summary>A fight that ended (CombatEventTracker): this player's own damage, healing and damage taken.</summary>
    public void OnFight(CombatEvent ev)
    {
        try
        {
            if (ev?.EndTime == null || !Take(out var who))
            {
                return;
            }

            var me = LocalObjectId();
            var all = ev.Participants.ToList();
            var mine = me == null ? null : all.FirstOrDefault(x => x.IsPlayer && x.ObjectId == me.Value);
            var secs = (ev.EndTime.Value - ev.StartTime).TotalSeconds;
            if (mine == null || mine.Damage + mine.Heal <= 0 || secs < 3)
            {
                return;
            }

            var row = new JsonObject
            {
                ["ref"] = ev.CombatEventId.ToString("N"),
                ["at"] = Ms(ev.StartTime),
                ["secs"] = Math.Round(secs, 1),
                ["c"] = ev.ContentType.ToString(),
                ["dmg"] = mine.Damage,
                ["heal"] = mine.Heal,
                ["taken"] = mine.TakenDamage,
                ["party"] = all.Count(x => x.IsPlayer),
            };
            lock (_lock)
            {
                var p = PendingOf(who);
                if (p.Fights.Count < MaxItems)
                {
                    p.Fights.Add(row);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "AlbionHub play stats: fight");
        }
    }

    /// <summary>A dungeon run that ended (DungeonController): what it gave and how long it took.</summary>
    public void OnDungeon(DungeonBaseFragment d)
    {
        try
        {
            if (d == null || !Take(out var who))
            {
                return;
            }

            var x = DungeonMapping.Mapping(d);
            var loot = x.Loot?.Sum(l => l.Quantity * FixPoint.FromInternalValue(l.EstimatedMarketValueInternal).DoubleValue) ?? 0;
            var chests = x.Events?.Count(e => e.IsChestOpen) ?? 0;
            if (x.TotalRunTimeInSeconds < 10 && x.Fame <= 0 && x.Silver <= 0 && loot <= 0)
            {
                return;
            }

            var start = Ms(x.EnterDungeonFirstTime);
            var row = new JsonObject
            {
                // map names may start with @ (instances); the site takes letters, digits and _ . : - in a ref
                ["ref"] = Regex.Replace($"{x.Mode}-{x.MainMapIndex}-{start}", @"[^\w.:\-]", "_"),
                ["at"] = start,
                ["secs"] = x.TotalRunTimeInSeconds,
                ["mode"] = x.Mode.ToString(),
                ["map"] = x.MainMapIndex ?? string.Empty,
                ["tier"] = (int) x.Tier,
                ["level"] = x.Level,
                ["party"] = x.PartySize,
                ["fame"] = Math.Round(x.Fame),
                ["silver"] = Math.Round(x.Silver),
                ["credits"] = Math.Round(x.ReSpec),
                ["might"] = Math.Round(x.Might),
                ["favor"] = Math.Round(x.Favor),
                ["fpoints"] = Math.Round(x.FactionCoins),
                ["chests"] = chests,
                ["loot"] = Math.Round(loot),
                ["died"] = x.KillStatus == KillStatus.LocalPlayerDead,
            };
            lock (_lock)
            {
                var p = PendingOf(who);
                if (p.Runs.Count < MaxItems)
                {
                    p.Runs.Add(row);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "AlbionHub play stats: dungeon");
        }
    }

    /// <summary>The resources gathered on a map the player just left (GatheringController), summed by hour and item.</summary>
    public void OnGathered(IReadOnlyList<Gathered> list)
    {
        try
        {
            if (list == null || list.Count == 0 || !Take(out var who))
            {
                return;
            }

            lock (_lock)
            {
                var p = PendingOf(who);
                foreach (var g in list)
                {
                    if (g == null || g.GainedTotalAmount <= 0 || string.IsNullOrEmpty(g.UniqueName))
                    {
                        continue;
                    }

                    var key = (HourOf(g.TimestampDateTimeUtc), g.UniqueName, g.ClusterIndex ?? string.Empty, g.HasBeenFished);
                    if (!p.Gather.TryGetValue(key, out var row))
                    {
                        if (p.Gather.Count >= MaxHours)
                        {
                            continue;
                        }

                        p.Gather[key] = row = new double[3];
                    }

                    row[0] += g.GainedTotalAmount;
                    row[1] += g.GainedFame;
                    row[2] += Math.Max(0, g.TotalMarketValue.DoubleValue);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "AlbionHub play stats: gathering");
        }
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(Every, ct).ConfigureAwait(false);
                    await FlushAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception e)
                {
                    Log.Debug(e, "AlbionHub play stats: send");
                }
            }
        }, ct);
    }

    /// <summary>On closing: what is waiting goes up now, for at most <paramref name="wait"/>.</summary>
    public void Stop(TimeSpan wait)
    {
        try
        {
            _cts?.Cancel();
            using var cts = new CancellationTokenSource(wait);
            Task.Run(() => FlushAsync(cts.Token)).Wait(wait);
        }
        catch
        {
            // closing anyway
        }
    }

    internal async Task FlushAsync(CancellationToken ct)
    {
        for (var round = 0; round < 20; round++)
        {
            var token = _settings.ReadToken();
            if (string.IsNullOrEmpty(token))
            {
                return;
            }

            Batch batch;
            lock (_lock)
            {
                if (_retry == null)
                {
                    var p = _byChar.Values.FirstOrDefault(x => !x.Empty);
                    if (p == null)
                    {
                        return;
                    }

                    _byChar.Remove(p.Char.Id);
                    _retry = Pack(p);
                }

                batch = _retry;
            }

            var answer = await _api.StatsAsync(token, batch.Body, ct).ConfigureAwait(false);
            if (answer.Ok)
            {
                lock (_lock)
                {
                    _retry = null;
                }

                _status.StatsSent += batch.Rows;
                continue;
            }

            if (answer.Status == 401)
            {
                lock (_lock)
                {
                    _retry = null;
                    _byChar.Clear();
                }

                Unlinked?.Invoke();
                return;
            }

            if (answer.Status is >= 400 and < 500 && answer.Status != 429)
            {
                // refused (too old, switched off, bad data): drop it so it cannot block the rest
                Log.Information("AlbionHub play stats: batch refused ({Status} {Error})", answer.Status, answer.Error);
                lock (_lock)
                {
                    _retry = null;
                }

                continue;
            }

            // offline or the site is busy: the same batch goes at the next round
            return;
        }
    }

    private static Batch Pack(Pending p)
    {
        var hours = new JsonArray();
        foreach (var ((hour, content), row) in p.Hours)
        {
            var o = new JsonObject { ["h"] = hour, ["c"] = content };
            for (var i = 0; i < Sums.Length; i++)
            {
                if (row[i] > 0)
                {
                    o[Sums[i]] = Math.Round(row[i]);
                }
            }

            hours.Add(o);
        }

        var gather = new JsonArray();
        foreach (var ((hour, item, map, fish), row) in p.Gather)
        {
            gather.Add(new JsonObject
            {
                ["h"] = hour, ["item"] = item, ["map"] = map, ["fish"] = fish,
                ["n"] = Math.Round(row[0]), ["fame"] = Math.Round(row[1]), ["value"] = Math.Round(row[2]),
            });
        }

        var body = new JsonObject
        {
            ["v"] = 1,
            ["id"] = Guid.NewGuid().ToString("N"),
            ["server"] = "asia",
            ["client"] = AlbionHubApi.Version,
            ["char"] = new JsonObject { ["id"] = p.Char.Id, ["name"] = p.Char.Name, ["guild"] = p.Char.Guild },
            ["hours"] = hours,
            ["gather"] = gather,
            ["runs"] = new JsonArray(p.Runs.Select(x => (JsonNode) x.DeepClone()).ToArray()),
            ["fights"] = new JsonArray(p.Fights.Select(x => (JsonNode) x.DeepClone()).ToArray()),
        };
        var json = Encoding.UTF8.GetBytes(body.ToJsonString());
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, true))
        {
            gz.Write(json, 0, json.Length);
        }

        return new Batch(ms.ToArray(), hours.Count + gather.Count + p.Runs.Count + p.Fights.Count);
    }
}
