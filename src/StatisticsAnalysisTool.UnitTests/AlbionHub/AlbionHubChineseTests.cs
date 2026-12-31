using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.AlbionHub;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StatisticsAnalysisTool.UnitTests.AlbionHub;

[TestFixture]
public class AlbionHubChineseTests
{
    private static Dictionary<string, Dictionary<string, string>> Read()
    {
        var file = string.Empty;
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null && !File.Exists(file); dir = dir.Parent)
        {
            file = Path.Combine(dir.FullName, "StatisticsAnalysisTool", "Localization", "localization.json");
        }

        var all = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        using var json = JsonDocument.Parse(File.ReadAllText(file));
        foreach (var word in json.RootElement.GetProperty("translations").EnumerateArray())
        {
            foreach (var value in word.GetProperty("tuv").EnumerateArray())
            {
                var lang = value.GetProperty("lang").GetString()!;
                if (!all.TryGetValue(lang, out var words))
                {
                    all[lang] = words = new Dictionary<string, string>();
                }

                words[word.GetProperty("tuid").GetString()!] = value.GetProperty("seg").GetString()!;
            }
        }

        return all;
    }

    [Test]
    public void AfterAddTo_NothingIsLeftInEnglish()
    {
        var all = Read();

        AlbionHubChinese.AddTo(all);

        all["en-US"].Keys.Except(all["zh-CN"].Keys).Should().BeEmpty("a new word of upstream needs its Chinese in AlbionHubChinese");
    }

    [Test]
    public void EveryWord_KeepsItsPlaceholders()
    {
        static string[] Marks(string text) => Regex.Matches(text, @"\{[^}]+\}").Select(m => m.Value).Order().ToArray();
        var english = Read()["en-US"];

        foreach (var (key, text) in AlbionHubChinese.Missing.Concat(AlbionHubChinese.Better))
        {
            english.Should().ContainKey(key);
            Marks(text).Should().Equal(Marks(english[key]), key);
        }
    }

    [Test]
    public void ATranslationOfUpstream_WinsOverTheFilledIn()
    {
        var all = new Dictionary<string, Dictionary<string, string>> { ["zh-CN"] = new() { ["SAVE"] = "储存" } };

        AlbionHubChinese.AddTo(all);

        all["zh-CN"]["SAVE"].Should().Be("储存");
        all["zh-CN"]["CANCEL"].Should().Be("取消");
        all["zh-CN"]["LOOT"].Should().Be("战利品");
    }
}
