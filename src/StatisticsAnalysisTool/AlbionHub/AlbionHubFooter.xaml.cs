using System.Windows.Controls;
using System.Windows.Navigation;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// The main window's footer in place of SAT's: 「AlbionHub 客户端 v1.0.4」 (en "AlbionHub Client v1.0.4") and two links,
/// albionhub.cn and the source code.
/// </summary>
public partial class AlbionHubFooter : UserControl
{
    public AlbionHubFooter()
    {
        InitializeComponent();
        NameAndVersion.Text = $"{AlbionHubText.AppName} v{AlbionHubApi.Version}";
    }

    private void Link_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        AlbionHubModule.OpenLink(e.Uri.AbsoluteUri);
        e.Handled = true;
    }
}
