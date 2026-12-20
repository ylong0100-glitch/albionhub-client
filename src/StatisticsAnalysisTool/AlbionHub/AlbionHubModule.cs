using Serilog;
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Manager;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// The AlbionHub part of the client. SAT's own code only calls Attach (packet receiver), Start (after the tracking
/// controller exists) and Stop (closing). Nothing leaves the computer until the player links an albionhub.cn account,
/// and then only while the game talks to the Asia server.
/// </summary>
public static class AlbionHubModule
{
    private static readonly MarketObserver Observer = new();
    private static TrackingController _tracking;
    private static CancellationTokenSource _pairing;

    /// <summary>Read once, on first use (the page may bind to it before Start runs).</summary>
    public static AlbionHubSettings Settings { get; } = AlbionHubSettings.Load();

    public static AlbionHubStatus Status { get; } = new();

    private static AlbionHubApi _api;

    private static AlbionHubApi Api => _api ??= new AlbionHubApi(Settings);
    private static UploadQueue _queue;
    private static PlayStats _play;

    // 你在这里: the newest map waits here; one sender at a time, so an older map never lands after a newer one
    private static readonly object WhereLock = new();
    private static (string Zone, string Name)? _whereNext;
    private static bool _whereSending;

    public static void Attach(ReceiverBuilder builder)
    {
        builder.AddObserver(Observer);
    }

    public static void Start(TrackingController tracking)
    {
        try
        {
            _tracking = tracking;
            _queue = new UploadQueue(Api, Settings, Status) { Unlinked = () => SetUnlinked(AlbionHubText.Get("AH_MSG_UNLINKED")) };

            var hasToken = !string.IsNullOrEmpty(Settings.ReadToken());
            Status.Linked = hasToken;
            Status.AccountName = hasToken ? Settings.LinkedName : string.Empty;

            Observer.Scans = rows =>
            {
                if (Status.Linked && Settings.UploadScans && !Status.ScansOff && IsAsia())
                {
                    _queue.Add(rows, Who(), false, Settings.Private);
                }
            };
            Observer.EncryptionSeen = encrypted => Status.Encrypted = encrypted;
            tracking.TradeController.TradesAdded += trades =>
            {
                if (Status.Linked && Settings.UploadTrades && !Status.TradesOff && IsAsia())
                {
                    // trades are always private on the site; the flag only follows the batch
                    _queue.Add(TradeMapper.Map(trades, ClusterController.CurrentCluster?.Index), Who(), true, true);
                }
            };

            if (tracking.ClusterController != null)
            {
                tracking.ClusterController.OnChangeCluster += cluster => QueueWhere(cluster?.Index, cluster?.UniqueName);
            }

            // 我的数据: the player's own fame, silver, dungeons, gathering and fights
            _play = new PlayStats(Api, Settings, Status)
            {
                Allowed = () => Status.Linked && Settings.UploadStats && !Status.StatsOff && IsAsia(),
                Who = Who,
                LocalObjectId = () => _tracking?.EntityController?.LocalUserData?.UserObjectId,
                Unlinked = () => SetUnlinked(AlbionHubText.Get("AH_MSG_UNLINKED")),
            };
            StatisticsAnalysisTool.Models.DashboardStatistics.EntryAdded += _play.OnEntry;
            StatisticsAnalysisTool.DamageMeter.CombatEventTracker.FightEnded += _play.OnFight;
            StatisticsAnalysisTool.Dungeon.DungeonController.DungeonFinished += _play.OnDungeon;
            StatisticsAnalysisTool.Gathering.GatheringController.GatheredClosed += _play.OnGathered;
            _play.Start();

            if (ServiceLocator.IsServiceInDictionary<AlbionServerDetectionService>())
            {
                var servers = ServiceLocator.Resolve<AlbionServerDetectionService>();
                Status.Server = ServerName(servers.CurrentServerLocation);
                servers.ServerChanged += (_, e) => Status.Server = ServerName(e.CurrentServer.ServerLocation);
            }

            _queue.Start();
            _ = CheckAsync();
            _ = UpdateLoopAsync();
            _ = AlbionHubUpdater.CleanUpAsync();
        }
        catch (Exception e)
        {
            Log.Error(e, "AlbionHub module could not start");
        }
    }

    /// <summary>亚服 / 美服 / 欧服 in SAT's own words, not the enum name (it showed "Unknown").</summary>
    private static string ServerName(ServerLocation location) => AlbionHubText.Get(location switch
    {
        ServerLocation.Asia => "ASIA_SERVER",
        ServerLocation.America => "AMERICA_SERVER",
        ServerLocation.Europe => "EUROPE_SERVER",
        _ => "UNKNOWN_SERVER",
    });

    public static void Stop()
    {
        _pairing?.Cancel();
        _queue?.Stop(TimeSpan.FromSeconds(3));
        _play?.Stop(TimeSpan.FromSeconds(3));
    }

    private static bool IsAsia()
    {
        try
        {
            return ServiceLocator.IsServiceInDictionary<AlbionServerDetectionService>()
                   && ServiceLocator.Resolve<AlbionServerDetectionService>().CurrentServerLocation == ServerLocation.Asia;
        }
        catch
        {
            return false;
        }
    }

    private static UploadQueue.CharInfo Who()
    {
        var u = _tracking?.EntityController?.LocalUserData;
        return u?.Guid == null ? null : new UploadQueue.CharInfo(u.Guid.Value.ToString(), u.Username ?? string.Empty, u.GuildName ?? string.Empty);
    }

    /// <summary>At start: the site's switches and notice, and whether the token still works.</summary>
    private static async Task CheckAsync()
    {
        try
        {
            var config = await Api.ConfigAsync(CancellationToken.None);
            if (config.Ok)
            {
                Status.Notice = config.Str("notice") ?? string.Empty;
                if (IsNewer(config.Str("min_version")))
                {
                    Status.Notice = $"{Status.Notice} {AlbionHubText.Get("AH_TOO_OLD")}".Trim();
                }
                else if (IsNewer(config.Str("latest_version")))
                {
                    Status.Notice = $"{Status.Notice} {AlbionHubText.Get("AH_UPDATE_NOTE")} {config.Str("latest_version")}".Trim();
                }

                // the site turns a kind off after a game patch scrambles it; a version below the minimum sends nothing
                var tooOld = IsNewer(config.Str("min_version"));
                Status.ScansOff = tooOld || config.Bool("upload", "scan") == false;
                Status.TradesOff = tooOld || config.Bool("upload", "trade") == false;
                Status.WhereOff = tooOld || config.Bool("upload", "where") == false;
                Status.StatsOff = tooOld || config.Bool("upload", "stats") == false;

                // a newer version installs itself; the program closes and reopens
                if (await TryUpdateAsync(config))
                {
                    return;
                }
            }

            var token = Settings.ReadToken();
            if (string.IsNullOrEmpty(token))
            {
                return;
            }

            var me = await Api.MeAsync(token, CancellationToken.None);
            if (me.Ok)
            {
                Status.AccountName = me.Str("user", "name") ?? Settings.LinkedName;
                if (Status.AccountName != Settings.LinkedName)
                {
                    Settings.LinkedName = Status.AccountName;
                    Settings.Save();
                }

                SendCurrentWhere();
            }
            else if (me.Status == 401)
            {
                SetUnlinked(AlbionHubText.Get("AH_MSG_UNLINKED"));
            }
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub start check failed");
        }
    }

    /// <summary>连接网站账号: get a code, open /link in the browser, wait for the player's answer (10 minutes at most).</summary>
    public static async Task LinkAsync()
    {
        _pairing?.Cancel();
        _pairing = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var ct = _pairing.Token;
        Status.Message = string.Empty;
        try
        {
            var start = await Api.StartLinkAsync(ct);
            if (!start.Ok)
            {
                Status.Message = start.Status == 0 ? AlbionHubText.Get("AH_MSG_OFFLINE") : $"{AlbionHubText.Get("AH_MSG_SERVER")} ({start.Status})";
                return;
            }

            var deviceCode = start.Str("device_code");
            var url = start.Str("verify_url_complete");
            var interval = Math.Max(5, start.Int("interval") ?? 5);
            if (string.IsNullOrEmpty(deviceCode))
            {
                Status.Message = $"{AlbionHubText.Get("AH_MSG_SERVER")} ({start.Status})";
                return;
            }

            Status.PairCode = start.Str("user_code") ?? string.Empty;
            PairUrl = url;
            OpenBrowser(url);

            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(interval), ct);
                var poll = await Api.PollTokenAsync(deviceCode, ct);
                if (poll.Ok)
                {
                    var token = poll.Str("token");
                    if (string.IsNullOrEmpty(token))
                    {
                        break;
                    }

                    Settings.WriteToken(token);
                    Settings.LinkedName = poll.Str("user", "name") ?? string.Empty;
                    Settings.Save();
                    Status.AccountName = Settings.LinkedName;
                    Status.Linked = true;
                    Status.Message = string.Empty;
                    SendCurrentWhere();
                    return;
                }

                switch (poll.Error)
                {
                    case "authorization_pending":
                        continue;
                    case "slow_down":
                        interval += 5;
                        continue;
                    case "access_denied":
                        Status.Message = AlbionHubText.Get("AH_MSG_DENIED");
                        return;
                    case "expired_token":
                        Status.Message = AlbionHubText.Get("AH_MSG_EXPIRED");
                        return;
                }

                if (poll.Status == 0 || poll.Status >= 500)
                {
                    continue;
                }

                Status.Message = $"{AlbionHubText.Get("AH_MSG_SERVER")} ({poll.Status})";
                return;
            }

            if (!Status.Linked)
            {
                Status.Message = AlbionHubText.Get("AH_MSG_EXPIRED");
            }
        }
        catch (OperationCanceledException)
        {
            // cancelled or 10 minutes passed
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub linking failed");
            Status.Message = AlbionHubText.Get("AH_MSG_OFFLINE");
        }
        finally
        {
            Status.PairCode = string.Empty;
        }
    }

    public static string PairUrl { get; private set; }

    /// <summary>Opens a page in the default browser (tests replace it).</summary>
    public static Action<string> Browser { get; set; } = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public static void CancelLink()
    {
        _pairing?.Cancel();
    }

    /// <summary>断开: the site forgets the token, this computer deletes it, nothing more is sent.</summary>
    public static async Task UnlinkAsync()
    {
        var token = Settings.ReadToken();
        if (!string.IsNullOrEmpty(token))
        {
            try
            {
                await Api.RevokeAsync(token, CancellationToken.None);
            }
            catch
            {
                // offline: the token is deleted here all the same, and can be revoked on the site
            }
        }

        SetUnlinked(string.Empty);
    }

    /// <summary>你在这里: send the map the player is on now (after linking, at start, when the switch is turned on).</summary>
    public static void SendCurrentWhere()
    {
        var cluster = ClusterController.CurrentCluster;
        QueueWhere(cluster?.Index, cluster?.UniqueName);
    }

    private static void QueueWhere(string zone, string name)
    {
        if (string.IsNullOrWhiteSpace(zone) || !Status.Linked || !Settings.ShareWhere || Status.WhereOff || !IsAsia())
        {
            return;
        }

        lock (WhereLock)
        {
            _whereNext = (zone.Trim(), name ?? string.Empty);
            if (_whereSending)
            {
                return;
            }

            _whereSending = true;
        }

        _ = Task.Run(WhereLoopAsync);
    }

    private static async Task WhereLoopAsync()
    {
        while (true)
        {
            (string Zone, string Name) next;
            lock (WhereLock)
            {
                if (_whereNext is null)
                {
                    _whereSending = false;
                    return;
                }

                next = _whereNext.Value;
                _whereNext = null;
            }

            try
            {
                var token = Settings.ReadToken();
                if (string.IsNullOrEmpty(token))
                {
                    continue;
                }

                var answer = await Api.WhereAsync(token, next.Zone, next.Name, CancellationToken.None).ConfigureAwait(false);
                if (answer.Status == 401)
                {
                    SetUnlinked(AlbionHubText.Get("AH_MSG_UNLINKED"));
                }
                else if (answer.Status == 426)
                {
                    Status.ScansOff = true;
                    Status.TradesOff = true;
                    Status.WhereOff = true;
                    Status.StatsOff = true;
                    Status.Message = AlbionHubText.Get("AH_TOO_OLD");
                }
            }
            catch (Exception e)
            {
                Log.Warning(e, "AlbionHub could not send the current map");
            }
        }
    }

    private static void SetUnlinked(string message)
    {
        Settings.WriteToken(string.Empty);
        Settings.LinkedName = string.Empty;
        Settings.Save();
        _queue?.Clear();
        Status.Linked = false;
        Status.AccountName = string.Empty;
        Status.Message = message;
    }

    public static void OpenBrowser(string url)
    {
        if (string.IsNullOrEmpty(url) || !AlbionHubSettings.IsAllowedSite(url))
        {
            return;
        }

        try
        {
            Browser(url);
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not open the browser");
        }
    }

    /// <summary>This client's source code (GPL-3.0); the footer and the licence line in Settings link to it.</summary>
    public const string SourceUrl = "https://github.com/ylong0100-glitch/albionhub-client";

    /// <summary>A link of the footer or the licence line: an albionhub.cn page, or the source code.</summary>
    public static void OpenLink(string url)
    {
        if (!string.Equals(url?.TrimEnd('/'), SourceUrl, StringComparison.OrdinalIgnoreCase))
        {
            OpenBrowser(url);
            return;
        }

        try
        {
            Browser(SourceUrl);
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not open the browser");
        }
    }

    private static bool IsNewer(string version)
    {
        return System.Version.TryParse(version, out var other)
               && System.Version.TryParse(AlbionHubApi.Version, out var have)
               && have < other;
    }

    /// <summary>Automatic updates: besides the check at start, every 6 hours.</summary>
    private static async Task UpdateLoopAsync()
    {
        while (true)
        {
            await Task.Delay(TimeSpan.FromHours(6));
            try
            {
                var config = await Api.ConfigAsync(CancellationToken.None);
                if (config.Ok && await TryUpdateAsync(config))
                {
                    return;
                }
            }
            catch (Exception e)
            {
                Log.Warning(e, "AlbionHub update check failed");
            }
        }
    }

    private static Task<bool> TryUpdateAsync(AlbionHubApi.Answer config)
    {
        var offer = AlbionHubUpdater.Read(config);
        return offer is null ? Task.FromResult(false) : AlbionHubUpdater.RunAsync(offer, message => Status.Message = message);
    }

    /// <summary>设置 → 检查更新: asks albionhub.cn for the newest version and installs it (SAT's own updater is off in this build).</summary>
    public static async Task CheckForUpdateAsync()
    {
        var config = await Api.ConfigAsync(CancellationToken.None);
        if (!config.Ok)
        {
            MessageBox.Show(AlbionHubText.Get("AH_MSG_OFFLINE"), "AlbionHub", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var offer = AlbionHubUpdater.Read(config);
        if (offer is null)
        {
            var latest = config.Str("latest_version");
            if (IsNewer(latest))
            {
                // newer, but not offered for automatic install: the download page
                OpenSite("/client");
                return;
            }

            MessageBox.Show($"{AlbionHubText.Get("AH_UPDATE_NONE")} ({AlbionHubApi.Version})", "AlbionHub", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show($"{AlbionHubText.Get("AH_UPDATE_NOTE")} {offer.Version}\n{AlbionHubText.Get("AH_UPDATE_ASK")}", "AlbionHub",
            MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (answer == MessageBoxResult.Yes && !await AlbionHubUpdater.RunAsync(offer, message => Status.Message = message))
        {
            MessageBox.Show(AlbionHubText.Get("AH_UPDATE_FAILED"), "AlbionHub", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static void OpenSite(string path)
    {
        OpenBrowser(Settings.SiteUrl.TrimEnd('/') + path);
    }
}
