using StatisticsAnalysisTool.ViewModels;
using System;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>What the AlbionHub page shows: linked or not, what went up, what waits, the last problem.</summary>
public sealed class AlbionHubStatus : BaseViewModel
{
    public bool Linked { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(NotLinked)); } }

    public bool NotLinked => !Linked;

    public string AccountName { get; set { field = value; OnPropertyChanged(); } } = string.Empty;

    /// <summary>Linking in progress: the code to confirm on the site.</summary>
    public string PairCode { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(Pairing)); OnPropertyChanged(nameof(NotPairing)); } } = string.Empty;

    public bool Pairing => !string.IsNullOrEmpty(PairCode);

    public bool NotPairing => !Pairing;

    public int ScansSent { get; set { field = value; OnPropertyChanged(); } }

    public int TradesSent { get; set { field = value; OnPropertyChanged(); } }

    /// <summary>我的数据: rows of play numbers sent (hours, runs, fights, gathering).</summary>
    public int StatsSent { get; set { field = value; OnPropertyChanged(); } }

    /// <summary>私人数据 as it counts now (the account's switch or the program's).</summary>
    public bool IsPrivate { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(ModeText)); } } = true;

    /// <summary>The account has 高级版 (own prices can be used on the site). True until the site has said so.</summary>
    public bool Member { get; set { field = value; OnPropertyChanged(nameof(ModeText)); } } = true;

    /// <summary>Where the market orders go: the line under the account.</summary>
    public string ModeText => AlbionHubText.Get(!IsPrivate ? "AH_MODE_PUBLIC" : Member ? "AH_MODE_PRIVATE" : "AH_MODE_PRIVATE_FREE");

    /// <summary>The market the player stands in; "" on another map, null while no map was seen (AlbionHubModule).</summary>
    public string Market { get; set { field = value; Changed(nameof(MarketText)); } }

    /// <summary>Orders were read that cannot be used: the map is unknown, or it is no market of the site.</summary>
    public bool MarketMissing { get; set { field = value; Changed(nameof(MarketMissing), nameof(MarketHint)); } }

    public string MarketText => Market == null ? AlbionHubText.Get("AH_MARKET_UNKNOWN") : Market.Length == 0 ? AlbionHubText.Get("AH_MARKET_NONE") : AlbionHubText.MarketName(Market);

    public string MarketHint => AlbionHubText.Get(Market == null ? "AH_MARKET_HINT" : "AH_MARKET_OTHER");

    /// <summary>The last market list read (time, item, orders).</summary>
    public string LastRead { get; set { field = value; OnPropertyChanged(); } } = "—";

    /// <summary>Market orders were read while the game talked to another server than Asia, or to one not known yet.</summary>
    public string ServerHint { get; set { field = value; Changed(nameof(ServerHint), nameof(HasServerHint)); } } = string.Empty;

    public bool HasServerHint => !string.IsNullOrEmpty(ServerHint);

    /// <summary>In every page's footer: sharing without an account is on (AlbionHubModule.ShowShareHint).</summary>
    public string ShareHint { get; set { field = value; Changed(nameof(ShareHint), nameof(FootText), nameof(HasFoot)); } } = string.Empty;

    /// <summary>The footer's line: what keeps the program from working comes first.</summary>
    public string FootText => HasCaptureHint ? CaptureHint : MarketMissing ? MarketHint : ShareHint;

    public bool HasFoot => !string.IsNullOrEmpty(FootText);

    private void Changed(params string[] names)
    {
        foreach (var name in names)
        {
            OnPropertyChanged(name);
        }

        if (System.Array.IndexOf(names, nameof(MarketMissing)) >= 0 || System.Array.IndexOf(names, nameof(MarketText)) >= 0)
        {
            OnPropertyChanged(nameof(MarketHint));
            OnPropertyChanged(nameof(FootText));
            OnPropertyChanged(nameof(HasFoot));
        }
    }

    public int Waiting { get; set { field = value; OnPropertyChanged(); } }

    public DateTime? LastUpload { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(LastUploadText)); } }

    public string LastUploadText => LastUpload?.ToLocalTime().ToString("HH:mm:ss") ?? "—";

    public string Server { get; set { field = value; OnPropertyChanged(); } } = "—";

    /// <summary>null: not known yet; true: this character's market answers come encrypted.</summary>
    public bool? Encrypted { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(EncryptedVisible)); } }

    public bool EncryptedVisible => Encrypted == true;

    public string Message { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasMessage)); } } = string.Empty;

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    /// <summary>The game runs and nothing of it arrives: what to change (AcceleratorHint). Empty: all is well.</summary>
    public string CaptureHint
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCaptureHint));
            OnPropertyChanged(nameof(FootText));
            OnPropertyChanged(nameof(HasFoot));
        }
    } = string.Empty;

    public bool HasCaptureHint => !string.IsNullOrEmpty(CaptureHint);

    /// <summary>From the site (albionhub.cn/api/client/v1/config).</summary>
    public string Notice { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasNotice)); } } = string.Empty;

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    /// <summary>The site turned this kind of upload off (after a game patch, until the client is fixed).</summary>
    public bool ScansOff { get; set; }

    public bool TradesOff { get; set; }

    public bool StatsOff { get; set; }

    /// <summary>Market orders of clients without an account are not taken.</summary>
    public bool OpenOff { get; set; }
}
