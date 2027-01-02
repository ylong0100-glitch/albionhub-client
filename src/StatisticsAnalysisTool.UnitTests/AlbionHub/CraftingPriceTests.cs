using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.AlbionHub;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Crafting;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models;
using System.IO;
using System.Text.Json.Nodes;

namespace StatisticsAnalysisTool.UnitTests.AlbionHub;

/// <summary>
/// The crafting page's prices (1.0.11). A player's page showed America's prices while the game was not running, did not know
/// what they had just looked up in the market, and never said where a price came from.
/// </summary>
[TestFixture]
public class CraftingPriceTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 8, 0, 0, DateTimeKind.Utc);

    private static long Ms(DateTime at) => new DateTimeOffset(at).ToUnixTimeMilliseconds();

    private static JsonObject Row(string item, long price, string city = "Lymhurst", string side = "offer", int quality = 1, DateTime? at = null, long amount = 1) => new()
    {
        ["k"] = "scan", ["item"] = item, ["q"] = quality, ["city"] = city, ["side"] = side, ["price"] = price, ["amount"] = amount, ["at"] = Ms(at ?? DateTime.UtcNow)
    };

    private static MarketResponse Market(string city, ulong sell = 0, double hours = 1, ulong buy = 0, int quality = 1) => new()
    {
        ItemTypeId = "T5_METALBAR", City = city, QualityLevel = quality, SellPriceMin = sell, SellPriceMinDate = sell > 0 ? Now.AddHours(-hours) : DateTime.MinValue,
        BuyPriceMax = buy, BuyPriceMaxDate = buy > 0 ? Now.AddHours(-hours) : DateTime.MinValue
    };

    private static MarketPrices.Answer Answer(params MarketResponse[] rows) => new() { Rows = [.. rows] };

    private static List<CraftingSellPriceOption> Buying(MarketPrices.Answer answer) => CraftingPrices.Of(answer, CraftingPricePreference.LowerIsBetter, 4m, 2.5m, Now);

    private static List<CraftingSellPriceOption> Selling(MarketPrices.Answer answer) => CraftingPrices.Of(answer, CraftingPricePreference.HigherIsBetter, 4m, 2.5m, Now);

    [TestCase(ServerLocation.Unknown, ServerLocation.Unknown, ServerLocation.Asia)]
    [TestCase(ServerLocation.Unknown, ServerLocation.Europe, ServerLocation.Europe)]
    [TestCase(ServerLocation.Asia, ServerLocation.America, ServerLocation.Asia)]
    public void WithoutTheGameTheChosenServerCounts_NeverAmericaBySilence(ServerLocation seen, ServerLocation chosen, ServerLocation expected) =>
        PriceServer.Of(seen, chosen).Should().Be(expected);

    [TestCase("0301", "Thetford")]
    [TestCase("1301", "Lymhurst")]
    [TestCase("2301", "Bridgewatch")]
    [TestCase("3301", "Martlock")]
    [TestCase("4301", "Fort Sterling")]
    public void APortalTownHasTheMarketOfItsCity(string map, string city) => SiteMarket.Name(map).Should().Be(city);

    [Test]
    public void WhatWasSeenIsKept_TheCheapestOfferAndTheHighestOrder()
    {
        var seen = new SeenPrices();
        var told = new List<string>();
        seen.Changed += told.AddRange;
        seen.Add([Row("T5_METALBAR", 1180, amount: 40), Row("T5_METALBAR", 1160, amount: 7), Row("T5_METALBAR", 9000), Row("T5_METALBAR", 900, side: "request"), Row("T5_METALBAR", 950, side: "request")], ServerLocation.Asia);

        var looks = seen.Of("T5_METALBAR", ServerLocation.Asia);
        looks.Should().HaveCount(2);
        looks.Single(l => !l.Request).Should().Match<SeenPrices.Look>(l => l.Price == 1160 && l.City == "Lymhurst" && l.Amount == 47);
        looks.Single(l => l.Request).Price.Should().Be(950);
        told.Should().Equal("T5_METALBAR");
        seen.Of("T5_METALBAR", ServerLocation.Europe).Should().BeEmpty();
    }

    [Test]
    public void ANewerLookReplacesAnOlderOne_AlsoWhenDearer_AndNeverTheOtherWayRound()
    {
        var seen = new SeenPrices();
        seen.Add([Row("T5_CLOTH", 1100, at: DateTime.UtcNow.AddHours(-2))], ServerLocation.Asia);
        seen.Add([Row("T5_CLOTH", 1250)], ServerLocation.Asia);
        seen.Add([Row("T5_CLOTH", 900, at: DateTime.UtcNow.AddHours(-5))], ServerLocation.Asia);
        seen.Of("T5_CLOTH", ServerLocation.Asia).Single().Price.Should().Be(1250);
    }

    [Test]
    public void OnAnUnknownMap_LaterPagesOfTheSameListAreNoNewBestPrice()
    {
        var seen = new SeenPrices();
        seen.Add([Row("T5_CLOTH", 1100, city: "")], ServerLocation.Asia);
        seen.Add([Row("T5_CLOTH", 1400, city: "")], ServerLocation.Asia);
        seen.Of("T5_CLOTH", ServerLocation.Asia).Single().Should().Match<SeenPrices.Look>(l => l.Price == 1100 && l.City == "");
    }

    [Test]
    public void TheStoreComesBackFromItsFile()
    {
        var file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "seen-" + Guid.NewGuid().ToString("N") + ".json");
        var seen = new SeenPrices(file);
        seen.Add([Row("T5_CLOTH", 1100)], ServerLocation.Asia);
        seen.Save();
        var again = new SeenPrices(file);
        again.Load();
        again.Of("T5_CLOTH", ServerLocation.Asia).Single().Price.Should().Be(1100);
        File.Delete(file);
    }

    [Test]
    public void TheSitesAnswerIsRead()
    {
        const string text = """{"server":"asia","items":{"T5_METALBAR":{"p":[["Lymhurst",1,1160,AT,1090,0,1300,AT,900,0]],"u":{"Lymhurst":[1100,1000,1200,5000]}},"T5_FARM_HORSE_GROWN":{"p":[],"r":[92632,32625]}}}""";
        var body = JsonNode.Parse(text.Replace("AT", Ms(Now.AddMinutes(-20)).ToString()));
        var answers = MarketPrices.Read(body)!;
        answers["T5_METALBAR"].Rows.Single().Should().Match<MarketResponse>(r => r.City == "Lymhurst" && r.SellPriceMin == 1160 && r.SellPriceMinDate == Now.AddMinutes(-20) && r.BuyPriceMax == 1090 && r.BuyPriceMaxDate == DateTime.MinValue && r.SellPriceMax == 1300);
        answers["T5_METALBAR"].Usual["lymhurst"].Average.Should().Be(1100m);
        answers["T5_FARM_HORSE_GROWN"].Raised.Should().Be(new MarketPrices.Raised(92632m, 32625m));
        MarketPrices.Read(JsonNode.Parse("""{"ok":false}""")).Should().BeNull();
    }

    [Test]
    public void TheNewerOfSiteAndOwnLookCounts()
    {
        var answer = Answer(Market("Lymhurst", 1300, hours: 3), Market("Thetford", 1091, hours: 1));
        SeenPrices.Look Look(string city, long price, double hours) => new(ServerLocation.Asia, "T5_METALBAR", 1, city, false, price, 1, Now.AddHours(-hours));
        var rows = MarketPrices.WithLooks(answer, [Look("Lymhurst", 1160, 0.2), Look("Thetford", 900, 9), Look("Martlock", 1130, 1)]).Rows;
        rows.Single(r => r.City == "Lymhurst").Should().Match<MarketResponse>(r => r.SellPriceMin == 1160 && r.IsSellSeenHere);
        rows.Single(r => r.City == "Thetford").Should().Match<MarketResponse>(r => r.SellPriceMin == 1091 && !r.IsSellSeenHere);
        rows.Single(r => r.City == "Martlock").SellPriceMin.Should().Be(1130);
        answer.Rows.Single(r => r.City == "Lymhurst").SellPriceMin.Should().Be(1300, "the answer is kept and used again");
    }

    [Test]
    public void BuyingTakesTheCheapestRecentOffer_WhatWasJustSeenGoesFirst()
    {
        var answer = Answer(Market("Lymhurst", 1160), Market("Thetford", 1091), Market("Martlock", 700, hours: 24 * 20), Market("Black Market", buy: 400));
        var options = Buying(answer);
        options.Select(o => o.City).Should().Equal("Thetford", "Lymhurst", "Martlock");
        CraftingPrices.Best(options, MarketLocation.Unknown, CraftingPricePreference.LowerIsBetter).City.Should().Be("Thetford");
        CraftingPrices.Best(options, MarketLocation.LymhurstMarket, CraftingPricePreference.LowerIsBetter).City.Should().Be("Lymhurst");

        var look = new SeenPrices.Look(ServerLocation.Asia, "T5_METALBAR", 1, "Lymhurst", false, 1170, 1, Now.AddMinutes(-5));
        var best = CraftingPrices.Best(Buying(MarketPrices.WithLooks(answer, [look])), MarketLocation.Unknown, CraftingPricePreference.LowerIsBetter);
        best.Should().Match<CraftingSellPriceOption>(o => o.City == "Lymhurst" && o.Price == 1170m && o.IsSeenHere);
    }

    [Test]
    public void AtTheBlackMarketOnlyOrdersForNormalQualityCount_WithoutASetupFee()
    {
        var options = Selling(Answer(Market("Black Market", buy: 9000, quality: 4), Market("Black Market", buy: 5000), Market("Caerleon", 5100)));
        options.Single(o => o.Location == MarketLocation.BlackMarket).Should().Match<CraftingSellPriceOption>(o => o.Price == 5000m && o.Value == 4800m && o.Kind == CraftingPriceKind.Order);
        CraftingPrices.Best(options, MarketLocation.Unknown, CraftingPricePreference.HigherIsBetter).Location.Should().Be(MarketLocation.BlackMarket, "4,800 against 4,768.5 after fees");
    }

    [Test]
    public void ABetterPieceForLessSetsTheListingPrice()
    {
        var option = Selling(Answer(Market("Caerleon", 5100), Market("Caerleon", 4900, quality: 2))).Single();
        option.Should().Match<CraftingSellPriceOption>(o => o.Price == 4900m && o.Quality == 2);
        option.DetailText.Should().Contain(AlbionHubText.Quality(2));
    }

    [Test]
    public void AWishFarAboveTheAverageIsNotCountedWith()
    {
        var answer = new MarketPrices.Answer { Rows = [Market("Caerleon", 400000)], Usual = { ["Caerleon"] = new MarketPrices.Usual(100000m, 90000m, 115000m, 12m) } };
        var options = Selling(answer);
        CraftingPrices.Best(options, MarketLocation.Unknown, CraftingPricePreference.HigherIsBetter).Should().Match<CraftingSellPriceOption>(o => o.Kind == CraftingPriceKind.Average && o.Price == 100000m);
        options.Single(o => o.Kind == CraftingPriceKind.Offer).Standing.Should().Be(AlbionHubText.Get("AH_PRICE_DREAM"));
    }

    [TestCase(1010, "AH_PRICE_LOW")]
    [TestCase(1190, "AH_PRICE_HIGH")]
    [TestCase(1100, null)]
    public void ThePlaceAmongTheLast15Days(int price, string? key) =>
        CraftingPrices.Standing(price, new MarketPrices.Usual(1100m, 1000m, 1200m, 50m)).Should().Be(key == null ? string.Empty : AlbionHubText.Get(key));

    [TestCase(1020, null)]
    [TestCase(1400, "AH_PRICE_HIGH")]
    [TestCase(800, "AH_PRICE_LOW")]
    public void WhenThePriceHardlyMoved_OnlyOneFarOutsideIsHighOrLow(int price, string? key) =>
        CraftingPrices.Standing(price, new MarketPrices.Usual(1020m, 1000m, 1040m, 50m)).Should().Be(key == null ? string.Empty : AlbionHubText.Get(key));

    // one dear day pulls the top up: 1,030 is among the lowest fifth then, and still above what it usually goes for
    [TestCase(1030, null)]
    [TestCase(1010, "AH_PRICE_LOW")]
    public void NothingAboveTheAverageIsCalledLow(int price, string? key) =>
        CraftingPrices.Standing(price, new MarketPrices.Usual(1020m, 1000m, 1300m, 50m)).Should().Be(key == null ? string.Empty : AlbionHubText.Get(key));

    [Test]
    public void ABoxKeepsWhatWasTyped_AndFollowsWhatWasPicked()
    {
        var box = 0m;
        var price = new CraftingPriceSource(CraftingPricePreference.LowerIsBetter);
        void Write(decimal value) { box = value; price.Changed(); }
        price.Take(Buying(Answer(Market("Lymhurst", 1160), Market("Thetford", 1091))), MarketLocation.Unknown, "", false, Write);
        (box, price.Way).Should().Be((1091m, CraftingPriceWay.Automatic));
        price.Note.Should().Contain(AlbionHubText.MarketName("Thetford"));

        price.Select(price.Options.Single(o => o.City == "Lymhurst"), MarketLocation.Unknown, Write);
        price.Take(Buying(Answer(Market("Lymhurst", 1200), Market("Thetford", 1000))), MarketLocation.Unknown, "", false, Write);
        (box, price.Way).Should().Be((1200m, CraftingPriceWay.Picked));

        Write(1111m);
        price.Take(Buying(Answer(Market("Thetford", 900))), MarketLocation.Unknown, "", false, Write);
        (box, price.Way).Should().Be((1111m, CraftingPriceWay.Typed));
        price.Select(price.Options[0], MarketLocation.Unknown, Write);
        (box, price.Way).Should().Be((900m, CraftingPriceWay.Automatic));
        price.Take([], MarketLocation.Unknown, "", false, Write);
        box.Should().Be(900m, "no answer empties no box");
    }

    [Test]
    public void AGrownAnimalCanBeCountedAtWhatRaisingCosts()
    {
        var answer = new MarketPrices.Answer { Rows = [Market("Lymhurst", 42000)], Raised = new MarketPrices.Raised(92632m, 32625m) };
        var box = 0m;
        var price = new CraftingPriceSource(CraftingPricePreference.LowerIsBetter);
        price.Take(Buying(answer), MarketLocation.Unknown, "nurtured", false, v => box = v);
        box.Should().Be(32625m);
        price.MarketPrice.Should().Be(42000m);
        price.Note.Should().Contain(AlbionHubText.Get("AH_RAISED"));
        Selling(answer).Should().NotContain(o => o.Kind == CraftingPriceKind.Raised);
    }

    [Test]
    public void JournalsCountByTheShareThatIsFilled_AndBearTheFees()
    {
        var result = new CraftingCalculator().Calculate(new CraftingCalculationInput
        {
            CraftingRuns = 1, AmountCrafted = 1, OutputUnitPrice = 1000m, SalesTaxPercent = 4m, SetupFeePercent = 0m, JournalSetupFeePercent = 2.5m, Resources = [],
            Journal = new CraftingJournalInput { FamePerRun = 1800m, MaxFamePerJournal = 3600m, EmptyJournalPrice = 2000m, FullJournalPrice = 10000m }
        });
        result.JournalCosts.Should().Be(1000m);
        result.JournalRevenue.Should().Be(4675m);
        result.SetupFee.Should().Be(0m);
        result.Profit.Should().Be(960m + 4675m - 1000m);
    }
}
