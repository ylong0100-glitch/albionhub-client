using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.AlbionHub;
using System;
using System.Collections.Generic;

namespace StatisticsAnalysisTool.UnitTests.AlbionHub;

/// <summary>The game runs and nothing arrives: which accelerator is it, and when is it said?</summary>
[TestFixture]
public class AcceleratorHintTests
{
    private static readonly DateTime Start = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

    [TestCase("AH_ACC_UU", "Albion-Online", "uu", "chrome")]
    [TestCase("AH_ACC_UU", "UU_ball")]
    [TestCase("AH_ACC_LEIGOD", "leigod")]
    [TestCase("AH_ACC_LEIGOD", "leigod_launcher")]
    [TestCase("AH_ACC_LEIGOD", "leishenSdk")]
    [TestCase("AH_ACC_XUNYOU", "xunyou")]
    [TestCase("AH_ACC_GEARUP", "GearUP_Booster")]
    [TestCase("AH_ACC_EXITLAG", "ExitLag")]
    [TestCase("AH_ACC_OTHER", "QiYou")]
    [TestCase("AH_ACC_NONE", "Albion-Online", "chrome", "explorer")]
    // names that only look alike: UU's helper stays in the tray for good, others have nothing to do with it
    [TestCase("AH_ACC_NONE", "uu_agent", "uuid", "nn")]
    public void Find_ShouldKnowTheAccelerator(string key, params string[] programs)
    {
        AcceleratorHint.Find(programs).Should().Be(key);
    }

    [Test]
    public void Check_WhilePacketsArrive_ShouldStaySilentAndNotAskForPrograms()
    {
        var asked = 0;
        var shown = Watch(() => Start.AddSeconds(-10), () => { asked++; return ["Albion-Online", "uu"]; }, 0, 15, 30);

        shown.Should().OnlyContain(x => x == string.Empty);
        asked.Should().Be(0);
    }

    [Test]
    public void Check_WithoutTheGame_ShouldStaySilent()
    {
        Watch(() => DateTime.MinValue, () => ["uu", "chrome"], 0, 60, 300).Should().OnlyContain(x => x == string.Empty);
    }

    [Test]
    public void Check_WithTheGameAndNoPackets_ShouldSpeakAfterAMinuteAndStopWhenPacketsCome()
    {
        var last = DateTime.MinValue;
        var shown = new List<string>();
        var hint = new AcceleratorHint(() => last, shown.Add, () => ["Albion-Online", "uu"]);

        hint.Check(Start);
        hint.Check(Start.AddSeconds(45));
        hint.Check(Start.AddSeconds(60));
        last = Start.AddSeconds(70);
        hint.Check(Start.AddSeconds(75));

        shown.Should().Equal(string.Empty, string.Empty, "AH_ACC_UU", string.Empty);
    }

    [Test]
    public void Check_AfterTheGameWasClosed_ShouldWaitAgain()
    {
        var programs = new List<string> { "Albion-Online", "leigod" };
        var shown = new List<string>();
        var hint = new AcceleratorHint(() => DateTime.MinValue, shown.Add, () => programs);

        hint.Check(Start);
        hint.Check(Start.AddSeconds(60));
        programs.Remove("Albion-Online");
        hint.Check(Start.AddSeconds(75));
        programs.Add("Albion-Online");
        hint.Check(Start.AddSeconds(90));

        shown.Should().Equal(string.Empty, "AH_ACC_LEIGOD", string.Empty, string.Empty);
    }

    [TestCase("AH_ACC_UU", "路由模式")]
    [TestCase("AH_ACC_LEIGOD", "模式三")]
    [TestCase("AH_ACC_XUNYOU", "路由模式")]
    [TestCase("AH_ACC_GEARUP", "路由模式")]
    [TestCase("AH_ACC_EXITLAG", "NDIS")]
    [TestCase("AH_ACC_OTHER", "路由模式")]
    [TestCase("AH_ACC_NONE", "Npcap")]
    public void EveryHint_ShouldNameWhatToChoose(string key, string word)
    {
        AlbionHubText.Zh(key).Should().Contain(word);
    }

    private static List<string> Watch(Func<DateTime> last, Func<IReadOnlyCollection<string>> programs, params int[] seconds)
    {
        var shown = new List<string>();
        var hint = new AcceleratorHint(last, shown.Add, programs);
        foreach (var s in seconds)
        {
            hint.Check(Start.AddSeconds(s));
        }

        return shown;
    }
}
