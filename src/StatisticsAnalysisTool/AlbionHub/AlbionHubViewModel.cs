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

    public AlbionHubViewModel()
    {
        Status.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AlbionHubStatus.IsPrivate) or nameof(AlbionHubStatus.Linked))
            {
                Refresh();
            }
        };
    }

    public AlbionHubStatus Status => AlbionHubModule.Status;

    /// <summary>This program's AlbionHub version (shows that an automatic update arrived).</summary>
    public string Version => AlbionHubApi.Version;

    private static AlbionHubSettings S => AlbionHubModule.Settings;

    /// <summary>Linked to no account: the market orders seen go to the public prices.</summary>
    public bool ShareOpen
    {
        get => S.ShareOpen;
        set { AlbionHubModule.SetShareOpen(value); OnPropertyChanged(); }
    }

    private bool _private = AlbionHubModule.Status.IsPrivate;

    /// <summary>私人数据. Shows the click at once and goes back when the site did not take it (AlbionHubModule.SetPrivateAsync).</summary>
    public bool Private
    {
        get => _private;
        set
        {
            if (_private != value)
            {
                _private = value;
                OnPropertyChanged();
                _ = AlbionHubModule.SetPrivateAsync(value);
            }
        }
    }

    /// <summary>The settings can change elsewhere (the link ended, the switch was turned on the site): read the switches again.</summary>
    public void Refresh()
    {
        _private = AlbionHubModule.Status.IsPrivate;
        OnPropertyChanged(nameof(Private));
        OnPropertyChanged(nameof(ShareOpen));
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
}
