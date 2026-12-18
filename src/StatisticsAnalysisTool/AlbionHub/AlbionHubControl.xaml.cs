using System.Windows;
using System.Windows.Controls;

namespace StatisticsAnalysisTool.AlbionHub;

public partial class AlbionHubControl : UserControl
{
    public AlbionHubControl()
    {
        InitializeComponent();
        DataContext = new AlbionHubViewModel();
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
