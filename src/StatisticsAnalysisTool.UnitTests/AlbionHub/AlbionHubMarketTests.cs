using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.AlbionHub;
using StatisticsAnalysisTool.Network;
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

/// <summary>Market orders from the packet to the site: which price counts, and what leaves the computer with and without an account.</summary>
[TestFixture]
[NonParallelizable]
public class AlbionHubMarketTests
{
    private const string ThetfordMarket = "0007";
    private const string Seller = "SomebodyElse";

    private static readonly string[] OpenFields = ["k", "item", "q", "city", "side", "price", "amount", "at"];

    /// <summary>One order as the game writes it.</summary>
    private static string Order(long id, long price, string item = "T4_BAG", string type = "offer", int amount = 1, string location = "", int quality = 1) => new JsonObject
    {
        ["Id"] = id, ["UnitPriceSilver"] = price * 10000, ["TotalPriceSilver"] = price * 10000 * amount, ["Amount"] = amount, ["Tier"] = 4, ["IsFinished"] = false,
        ["AuctionType"] = type, ["HasBuyerFetched"] = false, ["HasSellerFetched"] = false, ["SellerCharacterId"] = "11111111-2222-3333-4444-555555555555", ["SellerName"] = Seller,
        ["BuyerCharacterId"] = null, ["BuyerName"] = null, ["ItemTypeId"] = item, ["ItemGroupTypeId"] = item, ["EnchantmentLevel"] = 0, ["QualityLevel"] = quality,
        ["Expires"] = "2027-01-20T12:00:00.000000", ["ReferenceId"] = "x", ["LocationId"] = location
    }.ToJsonString();

    private sealed class Player
    {
        public MarketObserver Observer { get; } = new();
        public List<List<JsonObject>> Sent { get; } = [];
        public List<(string? Market, bool Unusable)> Places { get; } = [];
        public List<bool> Encrypted { get; } = [];
        public int Read { get; private set; }

        public Player(string map = ThetfordMarket)
        {
            Observer.Scans = rows => Sent.Add(rows);
            Observer.Seen = page => Read += page.Count;
            Observer.Place = (market, unusable) => Places.Add((market, unusable));
            Observer.EncryptionSeen = on => Encrypted.Add(on);
            if (map.Length > 0)
            {
                Observer.OnResponse((short) OperationCodes.Join, new Dictionary<byte, object> { [8] = map });
            }
        }

        public async Task<List<JsonObject>?> LooksAt(IEnumerable<string> orders, bool requests = false)
        {
            var before = Sent.Count;
            Observer.OnResponse((short) (requests ? OperationCodes.AuctionGetRequests : OperationCodes.AuctionGetOffers), new Dictionary<byte, object> { [0] = orders.ToArray() });
            await Observer.WhenRead();
            return Sent.Count > before ? Sent[^1] : null;
        }
    }

    private static IEnumerable<string> Page(int from, Func<int, long> price, string item = "T4_BAG", string type = "offer", int count = 50) =>
        Enumerable.Range(from, count).Select(i => Order(i, price(i), item, type));

    private static long Price(JsonObject r) => (long) r["price"]!;

    [Test]
    public async Task AnOrder_IsReadWithTheMarketThePlayerStandsIn_AndWithoutItsOwner()
    {
        var player = new Player();
        var rows = await player.LooksAt([Order(1, 500, amount: 7), Order(2, 520)]);

        rows.Should().HaveCount(2);
        ((string) rows![0]["city"]!).Should().Be("Thetford");
        Price(rows[0]).Should().Be(500);
        ((long) rows[0]["amount"]!).Should().Be(7);
        string.Join('\n', rows.Select(r => r.ToJsonString())).Should().NotContain(Seller).And.NotContain("11111111").And.NotContain("Seller").And.NotContain("Buyer");
        player.Places.Should().Equal(("Thetford", false));
    }

    [Test]
    public async Task WithoutAKnownMap_NothingIsSent_AndThePageSaysSo()
    {
        var player = new Player(map: "");
        (await player.LooksAt([Order(1, 500)])).Should().BeNull();
        player.Places.Should().Equal((null, true));
        player.Read.Should().Be(1);

        // the Black Market names itself
        var rows = await player.LooksAt([Order(2, 900, type: "request", location: "@BLACK_MARKET")], requests: true);
        ((string) rows!.Single()["city"]!).Should().Be("Black Market");

        // the next change of map settles it
        player.Observer.OnResponse((short) OperationCodes.ChangeCluster, new Dictionary<byte, object> { [0] = ThetfordMarket });
        (await player.LooksAt([Order(3, 510)])).Should().HaveCount(1);
        player.Places[^1].Should().Be(("Thetford", false));
    }

    [Test]
    public async Task OutsideTheSitesMarkets_NothingIsSent()
    {
        var player = new Player(map: "TNL-008");
        (await player.LooksAt([Order(1, 500)])).Should().BeNull();
        player.Places[^1].Should().Be(("", true));
    }

    [Test]
    public async Task ALaterPage_NeverBecomesTheLowestPrice()
    {
        var player = new Player();
        (await player.LooksAt(Page(1, i => 1000 + i))).Should().HaveCount(50);

        // far above the best one: nothing new to tell
        (await player.LooksAt(Page(51, i => 5000 + i))).Should().BeNull();
        player.Read.Should().Be(100);

        // the first page again: a new look, whatever it costs now
        (await player.LooksAt(Page(101, i => 1000 + i))).Should().HaveCount(50);
    }

    [Test]
    public async Task ALaterPageWithOrdersNearTheBest_BringsTheBestAlong()
    {
        var player = new Player();
        await player.LooksAt(Page(1, _ => 1000));
        var rows = await player.LooksAt(Page(51, i => i < 61 ? 1050 : 3000));

        rows!.Min(r => Price(r)).Should().Be(1000);
        rows!.Max(r => Price(r)).Should().Be(1050);
        rows.Should().HaveCount(60);
    }

    [Test]
    public async Task ALaterPageOfAMixedList_SendsTheItemsThatAreNew()
    {
        var player = new Player();
        await player.LooksAt(Page(1, i => 1000 + i));
        var rows = await player.LooksAt(Page(51, i => 5000 + i, count: 25).Concat(Page(76, i => 6000 + i, item: "T5_BAG", count: 25)));

        rows.Should().HaveCount(25).And.OnlyContain(r => (string) r["item"]! == "T5_BAG");
    }

    [Test]
    public async Task BuyOrders_GoOnDownwards()
    {
        var player = new Player();
        (await player.LooksAt(Page(1, i => 9000 - i, type: "request"), requests: true)).Should().HaveCount(50);
        (await player.LooksAt(Page(51, i => 3000 - i, type: "request"), requests: true)).Should().BeNull();
        (await player.LooksAt(Page(101, i => 9500 - i, type: "request"), requests: true)).Should().HaveCount(50);
    }

    [Test]
    public async Task AFullPageSortedSomeOtherWay_IsLeftOut()
    {
        var player = new Player();
        (await player.LooksAt(Page(1, i => 9000 - i))).Should().BeNull();
        (await player.LooksAt([Order(1, 900), Order(2, 100)])).Should().HaveCount(2, "a list that ends on its first page holds the best price in any order");
    }

    [Test]
    public void EncryptedAnswers_AreTheMarketsOnlyThereOrRightAfterAsking()
    {
        var walking = new Player(map: "0209");
        walking.Observer.OnEncrypted();
        walking.Encrypted.Should().BeEmpty();
        walking.Observer.OnRequest((short) OperationCodes.AuctionGetOffers, new Dictionary<byte, object>());
        walking.Observer.OnEncrypted();
        walking.Encrypted.Should().Equal(true);

        var standing = new Player();
        standing.Observer.OnEncrypted();
        standing.Encrypted.Should().Equal(true);
    }

    [Test]
    public async Task WithoutAnAccount_OnlyTheOrderItselfLeavesTheComputer()
    {
        var rows = await new Player().LooksAt([Order(4711, 500, amount: 7), Order(4712, 520)]);
        using var site = new Site();
        var (queue, status) = site.Client();
        queue.AddOpen(rows!);
        await Task.Run(() => queue.Stop(TimeSpan.FromSeconds(20)));

        var (head, body) = site.Requests.Single();
        head.Should().StartWith("POST /api/client/v1/public ");
        head.Should().NotContainEquivalentOf("authorization").And.NotContainEquivalentOf("cookie").And.NotContain(Environment.MachineName);
        var o = JsonNode.Parse(body)!.AsObject();
        o.Select(x => x.Key).ToArray().Should().Equal("v", "server", "batch");
        ((string) o["server"]!).Should().Be("asia");
        var batch = o["batch"]!.AsArray().Select(r => r!.AsObject()).ToList();
        batch.Should().HaveCount(2);
        batch.Should().OnlyContain(r => r.Select(x => x.Key).SequenceEqual(OpenFields));
        body.Should().NotContain("4711").And.NotContain(Seller);
        status.ScansSent.Should().Be(2);
        status.Waiting.Should().Be(0);
    }

    [Test]
    public async Task WithAnAccount_PrivateGoesUpAsPrivate()
    {
        var rows = await new Player().LooksAt([Order(1, 500)]);
        using var site = new Site();
        var (queue, _) = site.Client(token: "test");
        queue.Add(rows!, new UploadQueue.CharInfo("00000000-0000-0000-0000-000000000001", "Tester", ""), false, true);
        await Task.Run(() => queue.Stop(TimeSpan.FromSeconds(20)));

        var (head, body) = site.Requests.Single();
        head.Should().StartWith("POST /api/client/v1/upload ").And.ContainEquivalentOf("authorization: Bearer test");
        ((bool) JsonNode.Parse(body)!["private"]!).Should().BeTrue();
    }

    [Test]
    public async Task AnAccountsOrders_NeverGoUpWithoutIt()
    {
        var rows = await new Player().LooksAt([Order(1, 500)]);
        using var site = new Site();
        var (queue, status) = site.Client();
        queue.Add(rows!, null, false, true);
        await Task.Run(() => queue.Stop(TimeSpan.FromSeconds(5)));

        site.Requests.Should().BeEmpty();
        status.Waiting.Should().Be(0);
    }

    [Test]
    public async Task SharingTurnedOff_WhatWaitsStaysHere()
    {
        var rows = await new Player().LooksAt([Order(1, 500)]);
        using var site = new Site();
        var (queue, status) = site.Client();
        queue.AddOpen(rows!);
        status.Waiting.Should().Be(1);
        queue.DropOpen();
        await Task.Run(() => queue.Stop(TimeSpan.FromSeconds(5)));

        site.Requests.Should().BeEmpty();
        status.Waiting.Should().Be(0);
    }

    [Test]
    public async Task APageGoesUpAFewSecondsAfterItWasRead()
    {
        var rows = await new Player().LooksAt([Order(1, 500)]);
        using var site = new Site();
        var (queue, status) = site.Client();
        queue.Start();
        queue.AddOpen(rows!);
        for (var i = 0; i < 80 && status.ScansSent == 0; i++)
        {
            await Task.Delay(100);
        }

        status.ScansSent.Should().Be(1);
        queue.Stop(TimeSpan.FromSeconds(2));
    }

    [TestCase("zh-CN", "zh-CN")]
    [TestCase("zh-Hans-SG", "zh-CN")]
    [TestCase("zh-TW", "zh-TW")]
    [TestCase("zh-Hant-HK", "zh-TW")]
    [TestCase("en-US", "")]
    [TestCase("", "")]
    public void TheGuide_BeginsInChineseOnAChineseWindows(string windows, string language)
    {
        FirstStart.Language(windows).Should().Be(language);
    }

    [Test]
    public void SteamsLibraries_AreRead()
    {
        const string vdf = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t\t\"label\"\t\t\"\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\STEAM\"\n\t}\n}\n";
        FirstStart.SteamLibraries(vdf).Should().Equal(@"C:\Program Files (x86)\Steam", @"D:\STEAM");
        FirstStart.SteamLibraries("").Should().BeEmpty();
        FirstStart.GameFolder(_ => false).Should().BeEmpty();
        FirstStart.GameFolder(_ => true).Should().NotBeEmpty();
    }

    /// <summary>Stands in for the website: keeps what it is sent and answers {"ok":true}.</summary>
    private sealed class Site : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public List<(string Head, string Body)> Requests { get; } = [];

        public Site()
        {
            _listener.Start();
            _ = Task.Run(ServeAsync);
        }

        public (UploadQueue, AlbionHubStatus) Client(string token = "")
        {
            var settings = new AlbionHubSettings { InMemory = true, SiteUrl = $"http://127.0.0.1:{((IPEndPoint) _listener.LocalEndpoint).Port}" };
            settings.WriteToken(token);
            var status = new AlbionHubStatus();
            return (new UploadQueue(new AlbionHubApi(settings), settings, status), status);
        }

        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var head = new StringBuilder();
                    var one = new byte[1];
                    while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
                    {
                        await stream.ReadExactlyAsync(one);
                        head.Append((char) one[0]);
                    }

                    var length = Regex.Match(head.ToString(), @"^Content-Length: (\d+)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                    var body = new byte[int.Parse(length.Groups[1].Value)];
                    await stream.ReadExactlyAsync(body);
                    using var unzipped = new MemoryStream();
                    await using (var gz = new GZipStream(new MemoryStream(body), CompressionMode.Decompress))
                    {
                        await gz.CopyToAsync(unzipped);
                    }

                    Requests.Add((head.ToString(), Encoding.UTF8.GetString(unzipped.ToArray())));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 11\r\nConnection: close\r\n\r\n{\"ok\":true}"));
                }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException or IOException)
            {
                // the test is over
            }
        }

        public void Dispose() => _listener.Stop();
    }
}
