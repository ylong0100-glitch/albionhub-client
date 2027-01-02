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
        ["AH_INTRO"] = ("读取游戏集市窗口中的挂单，更新 albionhub.cn 上的价格。仅支持亚服。", "Reads the orders in the game's market window and updates the prices on albionhub.cn. Asia server only."),
        ["AH_NOT_LINKED"] = ("未连接账号", "No account connected"),
        ["AH_LINKED_AS"] = ("已连接账号：", "Connected as: "),
        ["AH_LINK"] = ("连接网站账号", "Connect account"),
        ["AH_UNLINK"] = ("断开", "Disconnect"),
        ["AH_CANCEL"] = ("取消", "Cancel"),
        ["AH_PAIR_HINT"] = ("浏览器已打开 albionhub.cn/link，请登录后确认以下配对码：", "Your browser opened albionhub.cn/link. Sign in and confirm this code:"),
        ["AH_OPEN_AGAIN"] = ("重新打开网页", "Open the page again"),
        ["AH_PRIVATE"] = ("私人数据", "Private prices"),
        ["AH_PRIVATE_HINT"] = ("开启：你浏览的挂单价格仅供自己使用，网站的查价格和倒卖扫描优先采用（高级版）。关闭：匿名补充到网站的公开价格，不含账号和角色。与网站「我的 → 客户端」中的开关相同。", "On: the prices you look at are only for you; price check and flips on the site use them first (高级版). Off: they go to the public prices without account or character. The same switch as on the site under My account → Client."),
        ["AH_SCANS"] = ("上传市场挂单", "Upload market orders"),
        ["AH_TRADES"] = ("上传我的买卖记录（记入投资账本）", "Upload my trades (to the ledger)"),
        ["AH_PREMIUM"] = ("已开通尊享特权（交易税 4%）", "I have Premium (4% tax)"),
        ["AH_SENT"] = ("本次已上传", "Sent this session"),
        ["AH_SCANS_SENT"] = ("条挂单", "orders"),
        ["AH_TRADES_SENT"] = ("笔买卖", "trades"),
        ["AH_STATS"] = ("上传我的游戏数据（网站「我的数据」）", "Upload my play stats (My data on the site)"),
        ["AH_STATS_HINT"] = ("声望、银币、地下城、采集和战斗伤害，按小时汇总。仅自己登录后可见，不含地图名和其他玩家的名字。", "Fame, silver, dungeons, gathering and fight damage by the hour. Only you can see them, signed in; no map names, no other players."),
        ["AH_STATS_SENT"] = ("条游戏数据", "play stat rows"),
        ["AH_WAITING"] = ("待上传", "Waiting"),
        ["AH_LAST"] = ("最近上传", "Last upload"),
        ["AH_VERSION"] = ("客户端版本", "Client version"),
        ["AH_SERVER"] = ("游戏服务器", "Game server"),
        ["AH_ENCRYPTED"] = ("该角色的集市数据已由游戏加密，无法读取挂单。", "The game encrypts this character's market data; orders cannot be read."),
        ["AH_TRADE_HINT"] = ("买卖记录来自「交易追踪」：请保持该功能开启，并在游戏中打开一次交易邮件。", "Trades come from Trade Monitoring: keep it on, and open each trade mail once in game."),
        ["AH_OPEN_ME"] = ("在网站上查看", "View on the site"),
        ["AH_MSG_SLOW"] = ("上传过于频繁，稍后自动继续", "Too fast; will continue shortly"),
        ["AH_MSG_OFFLINE"] = ("无法连接网站，稍后自动重试", "Cannot reach the site; will retry"),
        ["AH_MSG_SERVER"] = ("网站暂时出错，稍后重试", "Site error; will retry"),
        ["AH_MSG_DENIED"] = ("已在网页上拒绝连接", "Denied on the site"),
        ["AH_MSG_EXPIRED"] = ("配对码已过期，请重新连接", "The code expired; connect again"),
        ["AH_MSG_UNLINKED"] = ("连接已失效，请重新连接", "The connection was revoked; connect again"),
        ["AH_TOO_OLD"] = ("客户端版本过低，网站已停止接收其数据，请到 albionhub.cn/client 下载新版。", "This version is too old for the site; download the new one at albionhub.cn/client."),
        ["AH_UPDATE_NOTE"] = ("有新版本：", "New version available:"),
        ["AH_UPDATE_ASK"] = ("现在更新吗？客户端将自动重新打开。", "Update now? The client reopens by itself."),
        ["AH_UPDATE_NONE"] = ("已是最新版本", "You have the newest version"),
        ["AH_UPDATE_DOWNLOADING"] = ("正在下载新版本 {0}", "Downloading version {0}"),
        ["AH_UPDATE_PROGRESS"] = ("正在下载新版本 {0}：{1}%", "Downloading version {0}: {1}%"),
        ["AH_UPDATE_INSTALLING"] = ("正在安装 {0}，客户端随后自动重新打开", "Installing {0}; the client reopens by itself"),
        ["AH_UPDATE_FAILED"] = ("自动更新未完成，请到 albionhub.cn/client 下载新版。", "The update failed; download the new version at albionhub.cn/client."),
        ["AH_SHARE"] = ("匿名共享集市价格", "Share market prices anonymously"),
        ["AH_SHARE_TEXT"] = ("你在集市中浏览的挂单将更新到网站的公开价格，所有人可见。仅包含物品、品质、市场、价格、件数和时间，不含角色、账号和电脑信息。", "The orders you look at update the public prices on the site, for everybody. Only the item, quality, market, price, units and time; no character, account or computer."),
        ["AH_LINK_GAINS"] = ("连接账号后可用：私人数据（价格仅供自己使用）、投资账本自动记录买卖、我的数据。", "With an account: private prices (only for you), trades written to your ledger, My data."),
        ["AH_SHARE_HINT"] = ("匿名共享集市价格已开启，可在 AlbionHub 页关闭", "Market prices are shared anonymously; the AlbionHub page has the switch"),
        ["AH_MODE_PRIVATE"] = ("集市价格：仅供自己使用（私人数据已开启）", "Market prices: only for you (private is on)"),
        ["AH_MODE_PUBLIC"] = ("集市价格：匿名更新到网站的公开价格", "Market prices: update the public prices, without your name"),
        ["AH_MARKET"] = ("当前市场", "Market"),
        ["AH_MARKET_UNKNOWN"] = ("尚未识别", "Not known yet"),
        ["AH_MARKET_NONE"] = ("不在集市中", "Not in a market"),
        ["AH_MARKET_HINT"] = ("尚未识别所在城市，刚才读取的挂单未上传。请切换一次地图（如走出集市再返回），然后重新搜索。", "The city is not known yet, so the orders just read were not sent. Change the map once (leave the market and come back), then search again."),
        ["AH_MARKET_OTHER"] = ("当前市场不在收录范围，挂单不上传。收录范围：五大主城、红城、Brecilien 和黑市。", "Orders of this market are not collected. Collected: the five royal cities, Caerleon, Brecilien and the Black Market."),
        ["AH_READ"] = ("最近读取", "Last read"),
        ["AH_READ_ITEMS"] = ("{0} 等 {1} 种物品", "{0} and others, {1} items"),
        ["AH_MODE_PRIVATE_FREE"] = ("集市价格：私人数据已开启，不进入公开价格；在网站上使用自己的价格需要高级版", "Market prices: private is on, they stay out of the public prices; using them on the site needs 高级版"),
        ["AH_SERVER_WAIT"] = ("正在识别游戏服务器，刚才读取的挂单未上传，请重新搜索。", "The game server is not known yet, so the orders just read were not sent; search again."),
        ["AH_MSG_REGION"] = ("网站拒绝了本次上传（403）。请确认 albionhub.cn 未通过海外代理访问。", "The site refused the upload (403). Make sure albionhub.cn is not opened through a proxy abroad."),
        ["AH_OTHER_SERVER"] = ("当前游戏服务器不是亚服，挂单不上传。", "The game is not on the Asia server; orders are not sent."),
        ["AH_OPEN_PRICE"] = ("在网站上查看价格", "Prices on the site"),
        ["AH_MSG_PRIVATE"] = ("私人数据的设置未能保存，请检查网络后重试", "The private setting could not be saved; check the network and try again"),
        ["AH_MSG_PAUSED"] = ("此前设为私人数据，集市价格已停止上传；如需匿名共享，请勾选下方选项。", "Your prices were private, so sending has stopped; tick the option below to share them anonymously."),
        // AcceleratorHint: the game runs and nothing of it arrives
        ["AH_ACC_UU"] = ("尚未收到游戏数据。检测到 UU加速器：请选择「路由模式」重新加速，再重新进入游戏。", "No game data yet. UU Booster is running: choose its route mode, boost again, then enter the game again."),
        ["AH_ACC_LEIGOD"] = ("尚未收到游戏数据。检测到雷神加速器：请选择「模式三」重新加速，再重新进入游戏。仍未收到时，请依次尝试其他模式。", "No game data yet. Leigod is running: choose its mode 3 (模式三), boost again, then enter the game again. If nothing arrives, try its other modes."),
        ["AH_ACC_XUNYOU"] = ("尚未收到游戏数据。检测到迅游加速器：请选择「路由模式」重新加速，再重新进入游戏。", "No game data yet. Xunyou is running: choose its route mode, boost again, then enter the game again."),
        ["AH_ACC_GEARUP"] = ("尚未收到游戏数据。检测到 GearUP：请选择「路由模式」的节点重新加速，再重新进入游戏。", "No game data yet. GearUP is running: choose a node with routing mode, boost again, then enter the game again."),
        ["AH_ACC_EXITLAG"] = ("尚未收到游戏数据。检测到 ExitLag：请在它的设置中把数据包转发方式改为「Legacy - NDIS」，再重新进入游戏。", "No game data yet. ExitLag is running: set its packets redirection method to \"Legacy - NDIS\", then enter the game again."),
        ["AH_ACC_OTHER"] = ("尚未收到游戏数据。检测到游戏加速器：请选择「路由模式」重新加速，再重新进入游戏。", "No game data yet. A game accelerator is running: choose its route mode, boost again, then enter the game again."),
        ["AH_ACC_NONE"] = ("尚未收到游戏数据。进入游戏后仍未收到时，请确认已安装 Npcap；使用加速器或 VPN 时，请选择「路由模式」。", "No game data yet. If you are already in the game, check that Npcap is installed; with an accelerator or a VPN, choose its route mode."),
        // the crafting page's prices (CraftingPrices, CraftingPriceSource)
        ["AH_MARKET_BEST"] = ("各城最优", "Best of all markets"),
        ["AH_MARKET_NO_NAME"] = ("城市未识别", "City not known"),
        ["AH_MARKET_READ"] = ("在游戏集市中查看的价格会自动更新到本页。最近读取：", "Prices you look at in the game's market arrive here by themselves. Last read: "),
        ["AH_PRICE_NONE"] = ("暂无价格，请手动填写", "No price known; type one"),
        ["AH_PRICE_TYPED"] = ("手动填写", "Typed by hand"),
        ["AH_PRICE_SAVED"] = ("保存时的价格", "Price when it was saved"),
        ["AH_PRICE_ORDER"] = ("购入订单", "Buy order"),
        ["AH_PRICE_AVERAGE"] = ("近 15 天均价", "15-day average"),
        ["AH_PRICE_SEEN"] = ("游戏内查看", "Seen in the game"),
        ["AH_PRICE_LOW"] = ("近 15 天低位", "Low for 15 days"),
        ["AH_PRICE_HIGH"] = ("近 15 天高位", "High for 15 days"),
        ["AH_PRICE_DREAM"] = ("远高于均价", "Far above the average"),
        ["AH_PRICE_ELSEWHERE"] = ("{0}暂无价格，取自{1}", "No price in {0}; from {1}"),
        ["AH_PRICE_AUTO"] = ("自动选择", "Automatic"),
        ["AH_PRICE_AUTO_NONE"] = ("暂无可用价格", "No price to count with"),
        ["AH_RAISED"] = ("自己养", "Raised yourself"),
        ["AH_RAISED_PLAIN"] = ("饲料和幼崽成本，不培育", "Feed and young animal, not nurtured"),
        ["AH_RAISED_NURTURED"] = ("饲料和幼崽成本，培育（消耗专注点）", "Feed and young animal, nurtured with focus"),
        ["AH_AGE_NOW"] = ("刚刚", "just now"),
        ["AH_AGE_MINUTES"] = ("{0} 分钟前", "{0} min ago"),
        ["AH_AGE_HOURS"] = ("{0} 小时前", "{0} h ago"),
        ["AH_AGE_DAYS"] = ("{0} 天前", "{0} days ago"),
        ["AH_STATION_NOTE"] = ("每次制造消耗 {0} 营养，按此计费，与游戏相同", "One crafting uses {0} nutrition; the fee is charged by it, as in the game"),
        ["AH_STATION_FREE"] = ("T1、T2 物品在制造站免费制造", "Tier 1 and 2 items are crafted free of charge"),
        ["AH_HAND_MORE"] = ("材料已在手中时：直接出售材料约得 {0}，制作后出售约得 {1}，制作多得 {2}。", "With the materials at hand: sold as they are about {0}, crafted and sold about {1}; crafting brings {2} more."),
        ["AH_HAND_LESS"] = ("材料已在手中时：直接出售材料约得 {0}，制作后出售约得 {1}，制作少得 {2}。", "With the materials at hand: sold as they are about {0}, crafted and sold about {1}; crafting brings {2} less."),
        ["AH_PRICES_NEW"] = ("价格已更新", "Prices are up to date"),
        ["AH_PRICES_NEW_TYPED"] = ("价格已更新，手动填写的价格保持不变", "Prices are up to date; those typed by hand stay"),
        ["AH_PRICES_FAILED"] = ("价格获取失败，请检查网络后重试。在游戏集市中查看过的价格仍可使用。", "The prices could not be fetched; check the network and try again. Prices seen in the game still count."),
        // GPL-3.0 notice (Settings page): the only place in the program that names the original author
        ["AH_ABOUT"] = ("基于 Triky313 的 Statistics Analysis Tool 修改，按 GPL-3.0 开源，不提供任何担保。源码：", "Based on Triky313's Statistics Analysis Tool, open source under GPL-3.0, without any warranty. Source: "),
    };

    private static readonly Dictionary<string, string> Markets = new()
    {
        ["Thetford"] = "紫城", ["Lymhurst"] = "绿城", ["Bridgewatch"] = "黄城", ["Martlock"] = "蓝城", ["Fort Sterling"] = "白城", ["Caerleon"] = "红城", ["Black Market"] = "黑市"
    };

    /// <summary>A market as players call it (as on the site).</summary>
    public static string MarketName(string market) => IsChinese() && Markets.TryGetValue(market, out var zh) ? zh : market;

    private static readonly (string Zh, string En)[] Qualities = [("普通", "Normal"), ("良好", "Good"), ("优秀", "Outstanding"), ("杰出", "Excellent"), ("不凡", "Masterpiece")];

    /// <summary>1 … 5 as the game calls them.</summary>
    public static string Quality(int quality) => quality is < 1 or > 5 ? string.Empty : IsChinese() ? Qualities[quality - 1].Zh : Qualities[quality - 1].En;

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

    /// <summary>Two words of a title: Chinese ones without a blank between them.</summary>
    public static string Joined(string first, string second) => IsChinese() ? first + second : first + " " + second;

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
