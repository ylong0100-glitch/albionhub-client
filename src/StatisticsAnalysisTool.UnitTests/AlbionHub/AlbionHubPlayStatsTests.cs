using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.AlbionHub;
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Dungeon;
using StatisticsAnalysisTool.Dungeon.Models;
using StatisticsAnalysisTool.Gathering;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.UnitTests.AlbionHub;

/// <summary>What 我的数据 sends, read as it leaves the program: the numbers, and never which map they come from.</summary>
[TestFixture]
[NonParallelizable]
public class AlbionHubPlayStatsTests
{
    private const string Road = "TNL-008";
    private const string Surface = "0209";
    private const string HomeVariable = "ALBIONHUB_CLIENT_HOME";
    private string _home = "";
    private string? _homeBefore;

    [SetUp]
    public void SetUp()
    {
        _homeBefore = Environment.GetEnvironmentVariable(HomeVariable);
        _home = Path.Combine(Path.GetTempPath(), "ah-play-test-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable(HomeVariable, _home);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _homeBefore);
        if (Directory.Exists(_home))
        {
            Directory.Delete(_home, true);
        }
    }

    [Test]
    public async Task Gathering_IsSummedByHourAndItem_WithoutTheMap()
    {
        var hour = DateTime.UtcNow.Date.AddHours(5).AddMinutes(10);

        var sent = await SentAsync(stats => stats.OnGathered(
        [
            new Gathered { UniqueName = "T4_ORE", ClusterIndex = Road, TimestampUtc = hour.Ticks, GainedStandardAmount = 5 },
            new Gathered { UniqueName = "T4_ORE", ClusterIndex = Surface, TimestampUtc = hour.AddMinutes(20).Ticks, GainedStandardAmount = 3 },
        ]));

        var gather = JsonNode.Parse(sent)!["gather"]!.AsArray();
        gather.Count.Should().Be(1);
        ((double) gather[0]!["n"]!).Should().Be(8);
        ((string) gather[0]!["item"]!).Should().Be("T4_ORE");
        NamesNoMap(sent);
    }

    [Test]
    public async Task ADungeonRun_IsSent_WithoutTheMapItWasEnteredFrom()
    {
        var sent = await SentAsync(stats => stats.OnDungeon(
            new RandomDungeonFragment(Guid.NewGuid(), MapType.RandomDungeon, DungeonMode.Solo, Road) { Fame = 1200 }));

        var runs = JsonNode.Parse(sent)!["runs"]!.AsArray();
        runs.Count.Should().Be(1);
        ((string) runs[0]!["mode"]!).Should().Be("Solo");
        ((string) runs[0]!["ref"]!).Should().Be($"Solo-{(long) runs[0]!["at"]!}");
        NamesNoMap(sent);
    }

    private static void NamesNoMap(string sent)
    {
        sent.Should().NotContain(Road).And.NotContain($"\"{Surface}\"");
        Keys(JsonNode.Parse(sent)).Should().NotContain(new[] { "map", "zone", "cluster", "where" });
    }

    private static IEnumerable<string> Keys(JsonNode? node)
    {
        if (node is JsonObject o)
        {
            return o.SelectMany(x => Keys(x.Value).Prepend(x.Key));
        }

        return node is JsonArray a ? a.SelectMany(x => Keys(x)) : Enumerable.Empty<string>();
    }

    /// <summary>Lets the player do something and returns the JSON of the batch the site gets for it.</summary>
    private static async Task<string> SentAsync(Action<PlayStats> play)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var settings = new AlbionHubSettings { SiteUrl = $"http://127.0.0.1:{((IPEndPoint) listener.LocalEndpoint).Port}" };
            settings.WriteToken("test");
            var stats = new PlayStats(new AlbionHubApi(settings), settings, new AlbionHubStatus())
            {
                Allowed = () => true,
                Who = () => new UploadQueue.CharInfo("00000000-0000-0000-0000-000000000001", "Tester", ""),
            };
            play(stats);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var body = ReadOneAsync(listener, cts.Token);
            await stats.FlushAsync(cts.Token);
            return await body;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<string> ReadOneAsync(TcpListener listener, CancellationToken ct)
    {
        using var client = await listener.AcceptTcpClientAsync(ct);
        var stream = client.GetStream();
        var head = new StringBuilder();
        var one = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await stream.ReadExactlyAsync(one, ct);
            head.Append((char) one[0]);
        }

        head.ToString().Should().StartWith("POST /api/client/v1/stats ");
        var length = Regex.Match(head.ToString(), @"^Content-Length: (\d+)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        var body = new byte[int.Parse(length.Groups[1].Value)];
        await stream.ReadExactlyAsync(body, ct);
        using var unzipped = new MemoryStream();
        await using (var gz = new GZipStream(new MemoryStream(body), CompressionMode.Decompress))
        {
            await gz.CopyToAsync(unzipped, ct);
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 11\r\nConnection: close\r\n\r\n{\"ok\":true}"), ct);
        return Encoding.UTF8.GetString(unzipped.ToArray());
    }
}
