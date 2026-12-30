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
}
