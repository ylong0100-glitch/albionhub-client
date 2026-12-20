using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.AlbionHub;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.UnitTests.AlbionHub;

/// <summary>
/// The update download against a small local HTTP server that can cut a response off, ignore Range or send a wrong byte.
/// </summary>
[TestFixture]
public class AlbionHubUpdaterTests
{
    private string _dir = "";
    private byte[] _body = [];
    private string _sha = "";

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "ah-updater-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _body = RandomNumberGenerator.GetBytes(3_000_000);
        _sha = Convert.ToHexString(SHA256.HashData(_body));
        AlbionHubUpdater.RetryDelay = TimeSpan.Zero;
    }

    [TearDown]
    public void TearDown()
    {
        AlbionHubUpdater.RetryDelay = TimeSpan.FromSeconds(15);
        try
        {
            Directory.Delete(_dir, true);
        }
        catch
        {
            // a test's file may still be open; the temp folder is cleaned up anyway
        }
    }

    private string Target => Path.Combine(_dir, "AlbionHub-Client-v9.9.9-setup.exe");

    private AlbionHubUpdater.Offer OfferFrom(FakeServer server) => new("9.9.9", server.Url, _sha, _body.Length);

    private bool TargetIsTheInstaller() => File.Exists(Target) && Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Target))) == _sha;

    [Test]
    public async Task DownloadsTheWholeFile()
    {
        using var server = new FakeServer(_body, "ok");
        var shown = new List<int>();

        await AlbionHubUpdater.DownloadAsync(OfferFrom(server), Target, shown.Add);

        TargetIsTheInstaller().Should().BeTrue();
        File.Exists(Target + ".part").Should().BeFalse();
        server.Requests.Should().Equal("ok from=0");
        shown.Should().NotBeEmpty().And.BeInAscendingOrder().And.OnlyHaveUniqueItems();
        shown.Last().Should().Be(100);
    }

    [Test]
    public async Task ContinuesWhereACutOffTryStopped()
    {
        using var server = new FakeServer(_body, "cut", "ok");

        await AlbionHubUpdater.DownloadAsync(OfferFrom(server), Target);

        TargetIsTheInstaller().Should().BeTrue();
        server.Requests.Should().Equal("cut from=0", "ok from=1500000");
    }

    [Test]
    public async Task StartsOverWhenTheServerIgnoresRange()
    {
        using var server = new FakeServer(_body, "cut", "ignore-range");

        await AlbionHubUpdater.DownloadAsync(OfferFrom(server), Target);

        TargetIsTheInstaller().Should().BeTrue();
        server.Requests.Should().Equal("cut from=0", "ignore-range from=1500000");
    }

    [Test]
    public async Task DropsAFileWithTheWrongChecksum()
    {
        using var server = new FakeServer(_body, "corrupt");

        await FluentActions.Awaiting(() => AlbionHubUpdater.DownloadAsync(OfferFrom(server), Target))
            .Should().ThrowAsync<InvalidDataException>();

        File.Exists(Target).Should().BeFalse();
        File.Exists(Target + ".part").Should().BeFalse();
    }

    [Test]
    public async Task KeepsWhatItGotForTheNextRun()
    {
        using (var bad = new FakeServer(_body, "cut", "cut", "cut", "cut", "cut", "cut"))
        {
            await FluentActions.Awaiting(() => AlbionHubUpdater.DownloadAsync(OfferFrom(bad), Target))
                .Should().ThrowAsync<IOException>();

            bad.Requests.Should().HaveCount(6);
            new FileInfo(Target + ".part").Length.Should().Be(2_953_125);
        }

        using var good = new FakeServer(_body, "ok");

        await AlbionHubUpdater.DownloadAsync(OfferFrom(good), Target);

        TargetIsTheInstaller().Should().BeTrue();
        good.Requests.Should().Equal("ok from=2953125");
    }

    [Test]
    public async Task TriesTheMirrorFirstThenTheSite()
    {
        using var mirror = new FakeServer(_body, "cut", "cut");
        using var site = new FakeServer(_body, "ok");

        await AlbionHubUpdater.DownloadAsync(OfferFrom(site) with { Mirror = mirror.Url }, Target);

        TargetIsTheInstaller().Should().BeTrue();
        mirror.Requests.Should().Equal("cut from=0", "cut from=1500000");
        site.Requests.Should().Equal("ok from=2250000");
    }

    [Test]
    public void TakesAMirrorOnlyFromItsOwnGitHubReleases()
    {
        // parsed from text like the real config (a JsonValue made from a C# int does not read back as a long)
        AlbionHubUpdater.Offer ReadWith(string mirror) => AlbionHubUpdater.Read(new AlbionHubApi.Answer(200, JsonNode.Parse(new JsonObject
        {
            ["update"] = new JsonObject
            {
                ["version"] = "9.9.9", ["url"] = "https://albionhub.cn/api/client/v1/download/AlbionHub-Client-v9.9.9-windows-x64.exe",
                ["sha256"] = _sha, ["size"] = _body.Length, ["mirror"] = mirror,
            },
        }.ToJsonString())));

        var github = AlbionHubUpdater.MirrorPrefix + "ah-v9.9.9/AlbionHub-Client-v9.9.9-windows-x64.exe";
        ReadWith(github)!.Mirror.Should().Be(github);
        ReadWith("https://example.com/AlbionHub-Client-v9.9.9-windows-x64.exe")!.Mirror.Should().BeNull();
        ReadWith(null)!.Mirror.Should().BeNull();
    }

    /// <summary>
    /// Serves the installer once per connection. Modes, one per request: ok (honours Range), cut (sends half of what
    /// was asked for, then closes), ignore-range (always the whole file with 200), corrupt (one byte flipped).
    /// </summary>
    private sealed class FakeServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly byte[] _body;
        private readonly Queue<string> _modes;

        public FakeServer(byte[] body, params string[] modes)
        {
            _body = body;
            _modes = new Queue<string>(modes);
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint) _listener.LocalEndpoint).Port}/installer.exe";
            _ = AcceptAsync();
        }

        public string Url { get; }

        public List<string> Requests { get; } = [];

        public void Dispose() => _listener.Stop();

        private async Task AcceptAsync()
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync();
                }
                catch
                {
                    return; // stopped
                }

                _ = Task.Run(() => ServeAsync(client));
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                var head = new StringBuilder();
                var one = new byte[1];
                while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
                {
                    if (await stream.ReadAsync(one) == 0)
                    {
                        return;
                    }

                    head.Append((char) one[0]);
                }

                var range = Regex.Match(head.ToString(), @"^Range: bytes=(\d+)-", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                var from = range.Success ? int.Parse(range.Groups[1].Value) : 0;
                string mode;
                lock (_modes)
                {
                    mode = _modes.Count > 0 ? _modes.Dequeue() : "ok";
                }

                lock (Requests)
                {
                    Requests.Add($"{mode} from={from}");
                }

                if (mode == "ignore-range")
                {
                    from = 0;
                }

                var data = _body.AsSpan(from).ToArray();
                if (mode == "corrupt")
                {
                    data[data.Length / 2] ^= 0xFF;
                }

                var header = from > 0
                    ? $"HTTP/1.1 206 Partial Content\r\nContent-Length: {data.Length}\r\nContent-Range: bytes {from}-{_body.Length - 1}/{_body.Length}\r\nConnection: close\r\n\r\n"
                    : $"HTTP/1.1 200 OK\r\nContent-Length: {data.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
                await stream.WriteAsync(data.AsMemory(0, mode == "cut" ? data.Length / 2 : data.Length));
                await stream.FlushAsync();
            }
        }
    }
}
