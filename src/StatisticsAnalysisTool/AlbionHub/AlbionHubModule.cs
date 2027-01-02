using Serilog;
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Manager;
using StatisticsAnalysisTool.ViewModels;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// The AlbionHub part of the client. SAT's own code only calls Attach (packet receiver), Start (after the tracking
/// controller exists) and Stop (closing). Linked to no albionhub.cn account it sends the market orders the player looks at
/// to the site's public prices, and nothing else (UploadQueue.OpenFields; the page says so and has the switch). Trades and
/// play numbers need an account. All of it only while the game talks to the Asia server.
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

    /// <summary>The prices the player has seen in the game, kept on this computer (the crafting page calculates with them).</summary>
    internal static SeenPrices Looks { get; set; } = new(System.IO.Path.Combine(AlbionHubSettings.Dir, "seen-prices.json"));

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
            Status.IsPrivate = Settings.Private;
            ShowShareHint();

            Observer.Seen = page =>
            {
                Status.ServerHint = ServerHint();
                Status.LastRead = LastRead(page);
            };
            Looks.Load();
            Observer.Elsewhere = (rows, map) => Looks.Add(rows, PriceServer.Current, SiteMarket.AnyName(map));
            Observer.Scans = rows =>
            {
                Looks.Add(rows, PriceServer.Current);
                if (Status.ScansOff || !IsAsia())
                {
                    return;
                }

                if (Status.Linked)
                {
                    if (Settings.UploadScans)
                    {
                        _queue.Add(rows, Who(), false, Status.IsPrivate);
                    }
                }
                else if (Settings.ShareOpen && !Status.OpenOff)
                {
                    _queue.AddOpen(rows);
                }
            };
            Observer.Place = (market, unusable) =>
            {
                Status.Market = market;
                Status.MarketMissing = unusable;
            };
            Observer.Announce(ClusterController.CurrentCluster?.Index);
            Observer.EncryptionSeen = encrypted => Status.Encrypted = encrypted;
            tracking.TradeController.TradesAdded += trades =>
            {
                if (Status.Linked && Settings.UploadTrades && !Status.TradesOff && IsAsia())
                {
                    // trades are always private on the site; the flag only follows the batch
                    _queue.Add(TradeMapper.Map(trades, ClusterController.CurrentCluster?.Index), Who(), true, true);
                }
            };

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

                // while tracking is switched off nothing is missing
                _ = new AcceleratorHint(
                    () => IsTracking() ? servers.LastServerPacketReceivedUtc : DateTime.UtcNow,
                    key => Status.CaptureHint = key.Length == 0 ? string.Empty : AlbionHubText.Get(key)).WatchAsync();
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
        Looks.Save();
    }

    /// <summary>The site's answer with the market prices of these items, null when there is none (MarketPrices).</summary>
    internal static async Task<JsonNode> PricesAsync(IReadOnlyCollection<string> items, CancellationToken ct)
    {
        var answer = await Api.PricesAsync(items, ct).ConfigureAwait(false);
        return answer.Ok ? answer.Body : null;
    }

    private static bool IsTracking()
    {
        try
        {
            return ServiceLocator.IsServiceInDictionary<MainWindowViewModel>() && ServiceLocator.Resolve<MainWindowViewModel>().IsTrackingActive;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsAsia() => Server() == ServerLocation.Asia;

    private static ServerLocation Server()
    {
        try
        {
            return ServiceLocator.IsServiceInDictionary<AlbionServerDetectionService>()
                ? ServiceLocator.Resolve<AlbionServerDetectionService>().CurrentServerLocation
                : ServerLocation.Unknown;
        }
        catch
        {
            return ServerLocation.Unknown;
        }
    }

    /// <summary>Why the orders just read are not sent: another server, or (in the first seconds) none known yet.</summary>
    private static string ServerHint() => Server() switch
    {
        ServerLocation.Asia => string.Empty,
        ServerLocation.Unknown => AlbionHubText.Get("AH_SERVER_WAIT"),
        _ => AlbionHubText.Get("AH_OTHER_SERVER")
    };

    /// <summary>What the page shows of the last list read: the time, the item (or how many) and the orders.</summary>
    private static string LastRead(List<JsonObject> rows)
    {
        try
        {
            var items = rows.Select(r => r["item"]?.GetValue<string>() ?? string.Empty).Distinct().ToArray();
            LastItem = items[0];
            var name = ItemController.GetItemByUniqueName(items[0])?.LocalizedName;
            name = string.IsNullOrEmpty(name) ? items[0] : name;
            var what = items.Length == 1 ? name : string.Format(AlbionHubText.Get("AH_READ_ITEMS"), name, items.Length);
            return $"{DateTime.Now:HH:mm:ss}  {what}  {rows.Count} {AlbionHubText.Get("AH_SCANS_SENT")}";
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub could not name the last item");
            return $"{DateTime.Now:HH:mm:ss}  {rows.Count} {AlbionHubText.Get("AH_SCANS_SENT")}";
        }
    }

    /// <summary>The item of the last list read: the page links to its prices on the site.</summary>
    public static string LastItem { get; private set; } = string.Empty;

    /// <summary>
    /// Sharing without an account is new in 1.0.8 and on by itself: until the player has opened the AlbionHub page, the footer of
    /// every page says that it is on and where to turn it off.
    /// </summary>
    private static void ShowShareHint()
    {
        Status.ShareHint = !Status.Linked && Settings is { ShareOpen: true, ShareOpenSeen: false } ? AlbionHubText.Get("AH_SHARE_HINT") : string.Empty;
    }

    /// <summary>匿名共享集市价格 on or off. What still waits goes with it.</summary>
    public static void SetShareOpen(bool on)
    {
        Settings.ShareOpen = on;
        Settings.Save();
        Status.Message = string.Empty;
        if (!on)
        {
            _queue?.DropOpen();
        }
    }

    /// <summary>The AlbionHub page was opened.</summary>
    public static void PageSeen()
    {
        if (!Status.Linked && !Settings.ShareOpenSeen)
        {
            Settings.ShareOpenSeen = true;
            Settings.Save();
        }

        Status.ShareHint = string.Empty;
        if (Status.Linked && DateTime.UtcNow - _asked > TimeSpan.FromSeconds(30))
        {
            // the switch may have been turned on the site since
            _asked = DateTime.UtcNow;
            _ = AccountAsync();
        }
    }

    private static DateTime _asked = DateTime.MinValue;
    private static int _privateTurn;

    /// <summary>
    /// 私人数据 on or off. It is the account's switch, the same as on the site; until 1.0.8 the program had one of its own beside
    /// it, and turning that off changed nothing while the account's was on. On counts from this moment; off only once the
    /// site has taken it, so the page never says public while the site still keeps them private.
    /// </summary>
    public static async Task SetPrivateAsync(bool on)
    {
        var turn = ++_privateTurn;
        if (on)
        {
            Settings.Private = true;
            Settings.Save();
            Status.IsPrivate = true;
        }

        var answer = await Api.PrivateAsync(Settings.ReadToken(), on, CancellationToken.None);
        if (turn != _privateTurn)
        {
            // turned again meanwhile: the later click decides
            return;
        }

        if (answer.Ok)
        {
            Settings.Private = on;
            Settings.PrivateFromSite = true;
            Settings.Save();
        }
        else if (on && answer.Status == 403)
        {
            Settings.PrivateFromSite = false;
            Settings.Save();
        }

        // 403: an account without 高级版 cannot turn the site's switch on; the program's keeps them private all the same
        Status.Message = answer.Ok || (on && answer.Status == 403) ? string.Empty : AlbionHubText.Get("AH_MSG_PRIVATE");
        Status.IsPrivate = Settings.Private;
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
                Status.StatsOff = tooOld || config.Bool("upload", "stats") == false;
                Status.OpenOff = tooOld || config.Bool("upload", "open") == false;

                // a newer version installs itself; the program closes and reopens
                if (await TryUpdateAsync(config))
                {
                    return;
                }
            }

            await AccountAsync();
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub start check failed");
        }
    }

    /// <summary>Whose token this is, whether it still works, and the account's 私人数据 switch.</summary>
    private static async Task AccountAsync()
    {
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

            // private when either says so: nothing becomes public that the player kept private in one of the two places
            var site = me.Flag("account_private") ?? true;
            Settings.Private = site || (Settings.Private && !Settings.PrivateFromSite);
            Settings.PrivateFromSite = Settings.PrivateFromSite || Settings.Private == site;
            Settings.Save();
            Status.Member = me.Flag("member") ?? true;
            Status.IsPrivate = Settings.Private;
        }
        else if (me.Status == 401)
        {
            SetUnlinked(AlbionHubText.Get("AH_MSG_UNLINKED"));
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

                    // a new link starts with the account's own setting (高级版: private, 免费版: public)
                    var me = await Api.MeAsync(token, CancellationToken.None);
                    Settings.Private = me.Flag("account_private") ?? true;
                    Settings.PrivateFromSite = true;
                    Settings.Save();
                    Status.Member = me.Flag("member") ?? true;
                    Status.IsPrivate = Settings.Private;
                    Status.Linked = true;
                    Status.ShareHint = string.Empty;
                    Status.Message = string.Empty;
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

    private static void SetUnlinked(string message)
    {
        // what was private does not become public because the link is gone: sharing stops until the player turns it on
        if (Status.Linked && Status.IsPrivate && Settings.ShareOpen)
        {
            Settings.ShareOpen = false;
            message = $"{message} {AlbionHubText.Get("AH_MSG_PAUSED")}".Trim();
        }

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
