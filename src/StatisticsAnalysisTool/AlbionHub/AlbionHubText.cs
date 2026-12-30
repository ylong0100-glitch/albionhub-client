using StatisticsAnalysisTool.Localization;
using System.Collections.Generic;
using System.Globalization;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// AlbionHub's words (the AlbionHub page, the program's name in window titles, the tray and the footer): from SAT's
/// localization file when it has the key (zh-CN, en-US …), else built in here (Chinese when Windows or the chosen
/// language is Chinese, English otherwise), so the page reads right even with an older localization file.
/// Public for x:Static in XAML.
/// </summary>
public static class AlbionHubText
{
    private static readonly Dictionary<string, (string Zh, string En)> Builtin = new()
    {
        ["AH_APP_NAME"] = ("AlbionHub 客户端", "AlbionHub Client"),
        ["AH_TAB"] = ("AlbionHub", "AlbionHub"),
        ["AH_TITLE"] = ("连接 albionhub.cn", "Connect to albionhub.cn"),
        ["AH_INTRO"] = ("把游戏市场窗口里的挂单和你自己的买卖传到你在 albionhub.cn 的账号。只在亚服上传。", "Sends the orders in the game's market window and your own trades to your albionhub.cn account. Asia server only."),
        ["AH_NOT_LINKED"] = ("还没连接账号", "Not connected"),
        ["AH_LINKED_AS"] = ("已连接账号：", "Connected as: "),
        ["AH_LINK"] = ("连接网站账号", "Connect account"),
        ["AH_UNLINK"] = ("断开", "Disconnect"),
        ["AH_CANCEL"] = ("取消", "Cancel"),
        ["AH_PAIR_HINT"] = ("浏览器已打开 albionhub.cn/link，登录后确认这个配对码：", "Your browser opened albionhub.cn/link. Sign in and confirm this code:"),
        ["AH_OPEN_AGAIN"] = ("重新打开网页", "Open the page again"),
        ["AH_PRIVATE"] = ("私人数据（挂单价格只给自己用）", "Private (prices only for me)"),
        ["AH_PRIVATE_HINT"] = ("关掉后，看到的挂单价格匿名补进网站的公开价格，不带账号和角色；网站「我的 → 客户端」的私人数据开着时仍然只给你自己用。买卖记录一直只有你自己看得到。", "When off, the prices you see also fill the site's public prices, without your account or character; while 私人数据 is on under Me → Client on the site, they stay yours alone. Your trades always stay private."),
        ["AH_SCANS"] = ("上传市场挂单", "Upload market orders"),
        ["AH_TRADES"] = ("上传我的买卖（记进投资账本）", "Upload my trades (to the ledger)"),
        ["AH_PREMIUM"] = ("我有尊享特权（交易税 4%）", "I have Premium (4% tax)"),
        ["AH_SENT"] = ("这次已上传", "Sent this session"),
        ["AH_SCANS_SENT"] = ("条挂单", "orders"),
        ["AH_TRADES_SENT"] = ("笔买卖", "trades"),
        ["AH_STATS"] = ("上传我的游戏数据（网站「我的数据」）", "Upload my play stats (My data on the site)"),
        ["AH_STATS_HINT"] = ("声望、银币、地下城、采集和战斗伤害，按小时汇总。只有你自己登录后看得到，不带地图名和其他玩家的名字。", "Fame, silver, dungeons, gathering and fight damage, summed by hour. Only you see them when signed in; no map name and no other player's name is sent."),
        ["AH_STATS_SENT"] = ("条游戏数据", "play stat rows"),
        ["AH_WAITING"] = ("待上传", "Waiting"),
        ["AH_LAST"] = ("最近上传", "Last upload"),
        ["AH_VERSION"] = ("客户端版本", "Client version"),
        ["AH_SERVER"] = ("游戏服务器", "Game server"),
        ["AH_ENCRYPTED"] = ("这个角色的市场数据是加密的，读不到挂单。", "This character's market data is encrypted; orders cannot be read."),
        ["AH_TRADE_HINT"] = ("买卖来自「交易追踪」：请开启交易追踪，交易邮件要在游戏里点开一次。", "Trades come from Trade Monitoring: keep it on, and open each trade mail once in game."),
        ["AH_OPEN_ME"] = ("在网站上查看", "View on the site"),
        ["AH_MSG_SLOW"] = ("上传太快，稍后继续", "Too fast; will continue shortly"),
        ["AH_MSG_OFFLINE"] = ("连不上网站，稍后重试", "Cannot reach the site; will retry"),
        ["AH_MSG_SERVER"] = ("网站暂时出错，稍后重试", "Site error; will retry"),
        ["AH_MSG_DENIED"] = ("网页上点了拒绝", "Denied on the site"),
        ["AH_MSG_EXPIRED"] = ("配对码过期了，再点一次连接", "The code expired; connect again"),
        ["AH_MSG_UNLINKED"] = ("连接已失效，请重新连接", "The connection was revoked; connect again"),
        ["AH_TOO_OLD"] = ("客户端版本太旧，网站不再收它的数据，请到 albionhub.cn/client 下载新版。", "This version is too old for the site; download the new one at albionhub.cn/client."),
        ["AH_UPDATE_NOTE"] = ("有新版本：", "New version available:"),
        ["AH_UPDATE_ASK"] = ("现在更新？客户端会自动重开。", "Update now? The client reopens by itself."),
        ["AH_UPDATE_NONE"] = ("已经是最新版本", "You have the newest version"),
        ["AH_UPDATE_DOWNLOADING"] = ("正在下载新版本 {0}", "Downloading version {0}"),
        ["AH_UPDATE_PROGRESS"] = ("正在下载新版本 {0}：{1}%", "Downloading version {0}: {1}%"),
        ["AH_UPDATE_INSTALLING"] = ("正在安装 {0}，客户端马上自动重开", "Installing {0}; the client reopens by itself"),
        ["AH_UPDATE_FAILED"] = ("自动更新没成功，可以到 albionhub.cn/client 下载新版。", "The update failed; download the new version at albionhub.cn/client."),
        // AcceleratorHint: the game runs and nothing of it arrives
        ["AH_ACC_UU"] = ("尚未收到游戏数据。检测到 UU加速器：请选择「路由模式」重新加速，再重新进入游戏。", "No game data yet. UU Booster is running: choose its route mode, boost again, then enter the game again."),
        ["AH_ACC_LEIGOD"] = ("尚未收到游戏数据。检测到雷神加速器：请选择「模式三」重新加速，再重新进入游戏。仍未收到时，请依次尝试其他模式。", "No game data yet. Leigod is running: choose its mode 3 (模式三), boost again, then enter the game again. If nothing arrives, try its other modes."),
        ["AH_ACC_XUNYOU"] = ("尚未收到游戏数据。检测到迅游加速器：请选择「路由模式」重新加速，再重新进入游戏。", "No game data yet. Xunyou is running: choose its route mode, boost again, then enter the game again."),
        ["AH_ACC_GEARUP"] = ("尚未收到游戏数据。检测到 GearUP：请选择「路由模式」的节点重新加速，再重新进入游戏。", "No game data yet. GearUP is running: choose a node with routing mode, boost again, then enter the game again."),
        ["AH_ACC_EXITLAG"] = ("尚未收到游戏数据。检测到 ExitLag：请在它的设置中把数据包转发方式改为「Legacy - NDIS」，再重新进入游戏。", "No game data yet. ExitLag is running: set its packets redirection method to \"Legacy - NDIS\", then enter the game again."),
        ["AH_ACC_OTHER"] = ("尚未收到游戏数据。检测到游戏加速器：请选择「路由模式」重新加速，再重新进入游戏。", "No game data yet. A game accelerator is running: choose its route mode, boost again, then enter the game again."),
        ["AH_ACC_NONE"] = ("尚未收到游戏数据。进入游戏后仍未收到时，请确认已安装 Npcap；使用加速器或 VPN 时，请选择「路由模式」。", "No game data yet. If you are already in the game, check that Npcap is installed; with an accelerator or a VPN, choose its route mode."),
        // GPL-3.0 notice (Settings page): the only place in the program that names the original author
        ["AH_ABOUT"] = ("基于 Triky313 的 Statistics Analysis Tool 修改，按 GPL-3.0 开源，不提供任何担保。源码：", "Based on Triky313's Statistics Analysis Tool, open source under GPL-3.0, without any warranty. Source: "),
    };

    /// <summary>「AlbionHub 客户端」 / "AlbionHub Client": window titles, the tray, the footer.</summary>
    public static string AppName => Get("AH_APP_NAME");

    public static string Get(string key)
    {
        var text = LocalizationController.Translation(key);
        if (!string.IsNullOrEmpty(text) && text != key)
        {
            return text;
        }

        if (!Builtin.TryGetValue(key, out var pair))
        {
            return key;
        }

        return IsChinese() ? pair.Zh : pair.En;
    }

    /// <summary>The Chinese text built in here (tests).</summary>
    internal static string Zh(string key) => Builtin.TryGetValue(key, out var pair) ? pair.Zh : key;

    private static bool IsChinese()
    {
        var culture = Common.UserSettings.SettingsController.CurrentSettings?.CurrentCultureIetfLanguageTag;
        if (string.IsNullOrEmpty(culture))
        {
            culture = CultureInfo.CurrentUICulture.Name;
        }

        return culture.StartsWith("zh", System.StringComparison.OrdinalIgnoreCase);
    }
}
