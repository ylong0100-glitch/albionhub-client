using System.Windows;
using System.Windows.Controls;

namespace StatisticsAnalysisTool.AlbionHub;

public partial class AlbionHubControl : UserControl
{
    public AlbionHubControl()
    {
        InitializeComponent();
        var model = new AlbionHubViewModel();
        DataContext = model;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                model.Refresh();
                AlbionHubModule.PageSeen();
            }
        };
    }

    private void OpenPrice_Click(object sender, RoutedEventArgs e)
    {
        var item = AlbionHubModule.LastItem;
        AlbionHubModule.OpenSite(string.IsNullOrEmpty(item) ? "/market" : $"/market?item={System.Uri.EscapeDataString(item)}");
    }

    private async void Link_Click(object sender, RoutedEventArgs e)
    {
        await AlbionHubModule.LinkAsync();
    }

    private void OpenAgain_Click(object sender, RoutedEventArgs e)
    {
        AlbionHubModule.OpenBrowser(AlbionHubModule.PairUrl);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        AlbionHubModule.CancelLink();
    }

    private void OpenMe_Click(object sender, RoutedEventArgs e)
    {
        AlbionHubModule.OpenSite("/me#client");
    }

    private async void Unlink_Click(object sender, RoutedEventArgs e)
    {
        await AlbionHubModule.UnlinkAsync();
    }
}
