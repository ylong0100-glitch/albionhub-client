using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.AlbionHub;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Common.UserSettings;
using StatisticsAnalysisTool.Crafting;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Localization;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Models.ItemsJsonModel;
using StatisticsAnalysisTool.UserControls;
using StatisticsAnalysisTool.ViewModels;
using StatisticsAnalysisTool.Views;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StatisticsAnalysisTool.UnitTests.AlbionHub;

/// <summary>
/// Draws the AlbionHub page in every state and the first-start guide in Chinese, to be looked at before a release. Only when
/// ALBIONHUB_SHOTS names a folder: it loads the app's own resources, which the other tests do without, so the workflow runs it
/// in a process of its own.
/// </summary>
[TestFixture]
public class AlbionHubPictures
{
    private static readonly (string Name, Action<AlbionHubStatus> Set)[] States =
    [
        ("page-1-unlinked", _ => { }),
        ("page-2-unlinked-no-map", s => { s.Market = null; s.MarketMissing = true; s.LastRead = "—"; s.ScansSent = 0; s.LastUpload = null; }),
        ("page-3-pairing", s => s.PairCode = "KX7P-2MQD"),
        ("page-4-public", s => { s.Linked = true; s.AccountName = "玩家"; s.IsPrivate = false; }),
        ("page-5-private", s => { s.Linked = true; s.AccountName = "玩家"; s.IsPrivate = true; s.TradesSent = 12; s.StatsSent = 48; }),
        ("page-6-private-free", s => { s.Linked = true; s.AccountName = "玩家"; s.IsPrivate = true; s.Member = false; }),
        ("page-7-encrypted", s => { s.Encrypted = true; s.LastRead = "—"; s.ScansSent = 0; s.LastUpload = null; })
    ];

    /// <summary>The same page in a narrow column and four times as large, step by step, for guides and films.</summary>
    private static readonly (string Name, Action<AlbionHubStatus> Set)[] Steps =
    [
        ("narrow-1-in-the-market", s => { s.LastRead = "—"; s.ScansSent = 0; s.LastUpload = null; }),
        ("narrow-2-read", s => { s.ScansSent = 0; s.Waiting = 50; s.LastUpload = null; }),
        ("narrow-3-sent", _ => { }),
        ("narrow-4-not-shared", _ => AlbionHubModule.Settings.ShareOpen = false),
        ("narrow-5-pairing", s => s.PairCode = "KX7P-2MQD"),
        ("narrow-6-private", s => { s.Linked = true; s.AccountName = "玩家"; s.IsPrivate = true; }),
        ("narrow-7-public", s => { s.Linked = true; s.AccountName = "玩家"; s.IsPrivate = false; })
    ];

    [Test, Apartment(ApartmentState.STA)]
    public void Draw()
    {
        var folder = Environment.GetEnvironmentVariable("ALBIONHUB_SHOTS");
        if (string.IsNullOrEmpty(folder))
        {
            Assert.Ignore("ALBIONHUB_SHOTS is not set");
        }

        Directory.CreateDirectory(folder!);
        SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag = "zh-CN";
        LocalizationController.Init();
        LoadStyles();

        foreach (var (name, set) in States.Concat(Steps))
        {
            var s = AlbionHubModule.Status;
            AlbionHubModule.Settings.ShareOpen = true;
            s.Linked = false; s.PairCode = string.Empty; s.IsPrivate = true; s.Member = true; s.Encrypted = false;
            s.Server = "亚服"; s.Market = "Thetford"; s.MarketMissing = false; s.LastRead = "20:15:06  虹吸能量  50 条挂单";
            s.ScansSent = 50; s.TradesSent = 0; s.StatsSent = 0; s.Waiting = 0;
            s.LastUpload = new DateTime(2026, 12, 31, 20, 15, 8, DateTimeKind.Local);
            set(s);
            var narrow = name.StartsWith("narrow");
            Save(new AlbionHubControl(), narrow ? 470 : 1000, 0, Path.Combine(folder!, name + ".png"), narrow ? 4 : 1.5);
        }

        AlbionHubModule.Settings.ShareOpen = true;

        AlbionHubModule.Status.MarketMissing = false;
        AlbionHubModule.Status.ShareHint = AlbionHubText.Get("AH_SHARE_HINT");
        Save(new AlbionHubFooter(), 1000, 46, Path.Combine(folder!, "footer.png"));

        var window = new FirstStartGuideWindow();
        var guide = (FrameworkElement) window.Content;
        window.Content = null;
        guide.DataContext = window.DataContext;
        for (var step = 0; step < 5; step++)
        {
            typeof(FirstStartGuideViewModel).GetProperty(nameof(FirstStartGuideViewModel.CurrentStepIndex))!.SetValue(window.DataContext, step);
            Save(guide, 820, 560, Path.Combine(folder!, $"guide-{step + 1}.png"));
        }

        DrawCrafting(folder!);
    }

    public sealed class CraftingPage(CraftingBindings bindings)
    {
        public CraftingBindings CraftingBindings { get; } = bindings;
    }

    /// <summary>The crafting page with a mount of three materials and the site's prices: an own look, a grown animal, a price typed by hand.</summary>
    private static void DrawCrafting(string folder)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        static Item Thing(string id, string zh, ItemJsonObject info) => new() { UniqueName = id, LocalizedNames = new LocalizedNames { ZhCn = zh }, FullItemInformation = info };
        static CraftResource Of(string id, int count, string? returned = null) => new() { UniqueName = id, Count = count, MaxReturnAmount = returned! };
        ItemController.Items =
        [
            Thing("T5_MOUNT_ARMORED_HORSE", "专家级铠马", new Mount { ShopCategory = "mounts", CraftingRequirements = [new CraftingRequirements { CraftResource = [Of("T5_FARM_HORSE_GROWN", 1, "0"), Of("T5_CLOTH", 10), Of("T5_METALBAR", 20)] }] }),
            Thing("T5_FARM_HORSE_GROWN", "专家级成年马", new FarmableItem { ItemValue = "0" }),
            Thing("T5_CLOTH", "精布", new SimpleItem { ItemValue = "32" }),
            Thing("T5_METALBAR", "钛钢条", new SimpleItem { ItemValue = "32" })
        ];

        long Ago(double minutes) => DateTimeOffset.UtcNow.AddMinutes(-minutes).ToUnixTimeMilliseconds();
        MarketPrices.Site = (_, _) => Task.FromResult<JsonNode>(JsonNode.Parse(Regex.Replace("""
            {"server":"asia","items":{
              "T5_MOUNT_ARMORED_HORSE":{"p":[["Fort Sterling",1,109981,AGO(300),0,0],["Lymhurst",1,118000,AGO(75),0,0],["Black Market",1,0,0,104500,AGO(50)]],"u":{"Lymhurst":[112000,104000,121000,6]}},
              "T5_FARM_HORSE_GROWN":{"p":[["Lymhurst",1,42000,AGO(130),0,0]],"u":{},"r":[92632,32625]},
              "T5_CLOTH":{"p":[["Lymhurst",1,1092,AGO(22),0,0],["Thetford",1,1130,AGO(400),0,0]],"u":{"Lymhurst":[1210,1080,1400,9000]}},
              "T5_METALBAR":{"p":[["Thetford",1,1091,AGO(900),0,0]],"u":{}}}}
            """, @"AGO\((\d+)\)", m => Ago(double.Parse(m.Groups[1].Value)).ToString()))!);
        AlbionHubModule.Looks = new SeenPrices();
        AlbionHubModule.Settings.AnimalCost = string.Empty;
        AlbionHubModule.Looks.Add([new JsonObject { ["item"] = "T5_METALBAR", ["q"] = 1, ["city"] = "Lymhurst", ["side"] = "offer", ["price"] = 1160L, ["amount"] = 999L, ["at"] = Ago(3) }], PriceServer.Current);

        void Wait(Func<bool> done)
        {
            for (var i = 0; i < 100 && !done(); i++)
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Thread.Sleep(50);
            }
        }

        var page = new CraftingBindings();
        page.SelectItemSearchResult(new CraftingItemSearchResult { Name = "专家级铠马", Value = ItemController.Items[0] });
        page.StationFee = 400m;
        Wait(() => page.OutputPrice.Note.Length > 0);
        page.OutputUnitPrice.Should().Be(118000m);
        page.Resources.Single(r => r.UniqueName == "T5_METALBAR").UnitPrice.Should().Be(1160m, "what the player has just seen goes first");
        page.Resources.Single(r => r.UniqueName == "T5_FARM_HORSE_GROWN").UnitPrice.Should().Be(42000m);
        page.Calculation.NutritionConsumed.Should().Be(108m);
        page.Calculation.StationFee.Should().Be(432m);
        Save(new CraftingControl { DataContext = new CraftingPage(page) }, 1300, 1000, Path.Combine(folder, "crafting-1.png"));

        var horse = page.Resources.Single(r => r.UniqueName == "T5_FARM_HORSE_GROWN");
        page.SelectResourcePriceOption(horse, horse.Price.Options.Last());
        page.Resources.Single(r => r.UniqueName == "T5_CLOTH").UnitPrice = 1100m;
        page.SelectedMarketLocation = MarketLocation.BlackMarket;
        page.OutputUnitPrice.Should().Be(104500m);
        page.Calculation.SetupFee.Should().Be(0m);
        horse.UnitPrice.Should().Be(32625m);
        Save(new CraftingControl { DataContext = new CraftingPage(page) }, 1300, 1000, Path.Combine(folder, "crafting-2.png"));
        var list = new ListBox { ItemsSource = horse.Price.Options, Width = 400, ItemTemplate = (DataTemplate) new CraftingControl().Resources["CraftingPriceOptionTemplate"] };
        Save(list, 420, 0, Path.Combine(folder, "crafting-list.png"), 2);
        AlbionHubModule.Settings.AnimalCost = string.Empty;
    }

    /// <summary>The app's styles without the app: an App object starts the whole program as soon as the thread takes messages.</summary>
    private static void LoadStyles()
    {
        var file = string.Empty;
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null && !File.Exists(file); dir = dir.Parent)
        {
            file = Path.Combine(dir.FullName, "StatisticsAnalysisTool", "App.xaml");
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (Match style in Regex.Matches(File.ReadAllText(file), "ResourceDictionary Source=\"([^\"]+)\""))
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/StatisticsAnalysisTool;component/{style.Groups[1].Value}") });
        }
    }

    private static void Save(FrameworkElement element, double width, double height, string file, double scale = 1.5)
    {
        var host = new Border { Background = Application.Current.Resources["SolidColorBrush.Background.1"] as Brush, Child = element, Width = width };
        TextElement.SetFontSize(host, 13);
        for (var i = 0; i < 2; i++)
        {
            host.Measure(new Size(width, height > 0 ? height : double.PositiveInfinity));
            host.Arrange(new Rect(0, 0, width, height > 0 ? height : host.DesiredSize.Height));
            host.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }

        var picture = new RenderTargetBitmap((int) Math.Ceiling(host.ActualWidth * scale), (int) Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(host);
        host.Child = null;
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(file);
        png.Save(stream);
        new FileInfo(file).Length.Should().BeGreaterThan(1000);
    }
}
