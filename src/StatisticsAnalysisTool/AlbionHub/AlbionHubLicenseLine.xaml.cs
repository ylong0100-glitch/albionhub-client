using System.Windows.Controls;
using System.Windows.Navigation;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// One line in Settings: 「基于 Triky313 的 Statistics Analysis Tool 修改，按 GPL-3.0 开源，不提供任何担保。源码：github.com/…」.
/// </summary>
public partial class AlbionHubLicenseLine : UserControl
{
    public AlbionHubLicenseLine()
    {
        InitializeComponent();
        AboutText.Text = AlbionHubText.Get("AH_ABOUT");
    }

    private void Link_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        AlbionHubModule.OpenLink(e.Uri.AbsoluteUri);
        e.Handled = true;
    }
}
