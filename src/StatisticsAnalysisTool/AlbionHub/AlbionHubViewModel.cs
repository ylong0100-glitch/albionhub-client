using StatisticsAnalysisTool.ViewModels;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>The AlbionHub page: its words (T[key]), the status, and the switches (saved at once).</summary>
public sealed class AlbionHubViewModel : BaseViewModel
{
    public sealed class Words
    {
        public string this[string key] => AlbionHubText.Get(key);
    }

    public Words T { get; } = new();

    public AlbionHubStatus Status => AlbionHubModule.Status;

    /// <summary>This program's AlbionHub version (shows that an automatic update arrived).</summary>
    public string Version => AlbionHubApi.Version;

    private static AlbionHubSettings S => AlbionHubModule.Settings;

    public bool Private
    {
        get => S.Private;
        set { S.Private = value; S.Save(); OnPropertyChanged(); }
    }

    public bool UploadScans
    {
        get => S.UploadScans;
        set { S.UploadScans = value; S.Save(); OnPropertyChanged(); }
    }

    public bool UploadTrades
    {
        get => S.UploadTrades;
        set { S.UploadTrades = value; S.Save(); OnPropertyChanged(); }
    }

    public bool UploadStats
    {
        get => S.UploadStats;
        set { S.UploadStats = value; S.Save(); OnPropertyChanged(); }
    }

    public bool Premium
    {
        get => S.Premium;
        set { S.Premium = value; S.Save(); OnPropertyChanged(); }
    }

    public bool ShareWhere
    {
        get => S.ShareWhere;
        set
        {
            S.ShareWhere = value;
            S.Save();
            OnPropertyChanged();
            if (value)
            {
                AlbionHubModule.SendCurrentWhere();
            }
        }
    }
}
