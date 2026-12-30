using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.AlbionHub;
using StatisticsAnalysisTool.Common.UserSettings;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;

namespace StatisticsAnalysisTool.UnitTests.AlbionHub;

/// <summary>
/// The program's name in the window titles, the tray and the footer; the footer and the licence line in Settings.
/// CI never opens the main window (no game files there), so the new controls are loaded here.
/// </summary>
[TestFixture]
[NonParallelizable]
public class AlbionHubBrandingTests
{
    private string? _culture;

    [SetUp]
    public void SetUp()
    {
        _culture = SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag;
    }

    [TearDown]
    public void TearDown()
    {
        SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag = _culture;
    }

    [TestCase("zh-CN", "AlbionHub 客户端")]
    [TestCase("zh-TW", "AlbionHub 客户端")]
    [TestCase("en-US", "AlbionHub Client")]
    [TestCase("de-DE", "AlbionHub Client")]
    public void AppName_FollowsTheLanguage(string culture, string expected)
    {
        SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag = culture;

        AlbionHubText.AppName.Should().Be(expected);
    }

    [Test]
    public void AppName_WorksInXaml()
    {
        SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag = "en-US";
        const string xaml = "<TextBlock xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
                            + "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" "
                            + "xmlns:ah=\"clr-namespace:StatisticsAnalysisTool.AlbionHub;assembly=StatisticsAnalysisTool\" "
                            + "Text=\"{x:Static ah:AlbionHubText.AppName}\" />";

        var text = RunOnSta(() => ((TextBlock) XamlReader.Parse(xaml)).Text);

        text.Should().Be("AlbionHub Client");
    }

    [Test]
    public void Footer_ShowsTheClientNameAndVersion()
    {
        SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag = "zh-CN";

        var text = RunOnSta(() => new AlbionHubFooter().NameAndVersion.Text);

        text.Should().Be($"AlbionHub 客户端 v{AlbionHubApi.ModuleVersion}");
    }

    [Test]
    public void Footer_ShowsWhatToChangeWhenNothingArrives()
    {
        var (shown, visible, hidden) = RunOnSta(() =>
        {
            var footer = new AlbionHubFooter();
            AlbionHubModule.Status.CaptureHint = "请选择「路由模式」";
            Settle();
            var text = footer.CaptureHint.Text;
            var seen = footer.CaptureHint.Visibility;
            AlbionHubModule.Status.CaptureHint = string.Empty;
            Settle();
            return (text, seen, footer.CaptureHint.Visibility);
        });

        shown.Should().Be("请选择「路由模式」");
        visible.Should().Be(Visibility.Visible);
        hidden.Should().Be(Visibility.Collapsed);
    }

    /// <summary>Lets the bindings of this thread catch up.</summary>
    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    [TestCase("zh-CN", "基于 Triky313 的 Statistics Analysis Tool 修改，按 GPL-3.0 开源，不提供任何担保。源码：")]
    [TestCase("en-US", "Based on Triky313's Statistics Analysis Tool, open source under GPL-3.0, without any warranty. Source: ")]
    public void LicenceLine_SaysWhatItIsBasedOn(string culture, string expected)
    {
        SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag = culture;

        var text = RunOnSta(() => new AlbionHubLicenseLine().AboutText.Text);

        text.Should().Be(expected);
    }

    /// <summary>
    /// Texts shown in the program name it AlbionHub Client, not the original tool. Left out: texts only the removed
    /// donation page and the unused info window show.
    /// </summary>
    [Test]
    public void Translations_DoNotNameTheOriginalTool()
    {
        var notShown = new HashSet<string> { "DONATION_DESCRIPTION", "DESCRIPTION_TRACK_MY_GAME_DETAILS_3" };
        using var json = JsonDocument.Parse(File.ReadAllText(LocalizationFile()));

        var found = (from t in json.RootElement.GetProperty("translations").EnumerateArray()
                     let key = t.GetProperty("tuid").GetString()
                     where !notShown.Contains(key!)
                     from v in t.GetProperty("tuv").EnumerateArray()
                     let seg = v.GetProperty("seg").GetString() ?? ""
                     where seg.Contains("Statistics Analysis", StringComparison.OrdinalIgnoreCase)
                           || seg.Contains("StatisticsAnalysis", StringComparison.OrdinalIgnoreCase)
                           || seg.Contains("Triky313", StringComparison.OrdinalIgnoreCase)
                     select $"{key} {v.GetProperty("lang").GetString()}: {seg}").ToList();

        found.Should().BeEmpty();
    }

    private static string LocalizationFile()
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "StatisticsAnalysisTool", "Localization", "localization.json");
            if (File.Exists(file))
            {
                return file;
            }
        }

        throw new FileNotFoundException("src/StatisticsAnalysisTool/Localization/localization.json not found above the test folder");
    }

    private static T RunOnSta<T>(Func<T> func)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = func();
            }
            catch (Exception e)
            {
                error = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error != null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }

        return result;
    }
}
