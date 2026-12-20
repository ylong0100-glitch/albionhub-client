using Serilog;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// Automatic updates. The site's config names the newest installer: version, address on albionhub.cn, SHA-256 and
/// size. When it is newer than this build, the installer is downloaded to %TEMP%, checked, started silently, and this
/// program closes so its files can be replaced; the installer opens the new version when it is done.
/// </summary>
public static class AlbionHubUpdater
{
    /// <summary>
    /// Mirror (1.0.5): the same installer on the GitHub release, tried first; the site's line is shared and slow at busy
    /// times. The SHA-256 from albionhub.cn is checked whichever source sent the bytes.
    /// </summary>
    public sealed record Offer(string Version, string Url, string Sha256, long Size, string Mirror = null);

    /// <summary>The only place a mirror may point: this program's own GitHub releases.</summary>
    internal const string MirrorPrefix = "https://github.com/ylong0100-glitch/albionhub-client/releases/download/";

    /// <summary>Tries that go to the mirror before the site.</summary>
    internal const int MirrorTries = 2;

    private const long MaxBytes = 400L * 1024 * 1024;
    private const string InstallerArgs = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /SP-";
    private static int _busy;

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"AlbionHubClient/{AlbionHubApi.Version} (SAT {AlbionHubApi.BaseVersion}; Windows)");
        return http;
    }

    /// <summary>The config's "update" object when it names a newer version from albionhub.cn, else null.</summary>
    public static Offer Read(AlbionHubApi.Answer config)
    {
        var version = config.Str("update", "version");
        var url = config.Str("update", "url");
        var sha256 = config.Str("update", "sha256");
        var size = config.Long("update", "size") ?? 0;
        var mirror = config.Str("update", "mirror");
        if (mirror != null && (!mirror.StartsWith(MirrorPrefix, StringComparison.Ordinal) || !Uri.TryCreate(mirror, UriKind.Absolute, out _)))
        {
            mirror = null;
        }

        if (!IsNewer(version)
            || string.IsNullOrEmpty(url) || !AlbionHubSettings.IsAllowedSite(url)
            || sha256 is not { Length: 64 } || !IsHex(sha256)
            || size <= 0 || size > MaxBytes)
        {
            return null;
        }

        return new Offer(version, url, sha256, size, mirror);
    }

    public static bool IsNewer(string version)
    {
        return Version.TryParse(version, out var other)
               && Version.TryParse(AlbionHubApi.Version, out var have)
               && have < other;
    }

    /// <summary>Downloads, checks and starts the installer, then closes this program. False when nothing was started.</summary>
    private static string Folder => Path.Combine(Path.GetTempPath(), "AlbionHubClient-update");

    /// <summary>Wait before the next download try (tests set it to zero).</summary>
    internal static TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>A try stops when nothing arrives for this long.</summary>
    internal static TimeSpan StallTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// A minute after start, deletes downloaded installers that are not newer than this program,
    /// the one that just updated it included (about 110 MB in %TEMP%).
    /// </summary>
    public static async Task CleanUpAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1));
            if (Volatile.Read(ref _busy) != 0 || !Directory.Exists(Folder))
            {
                return;
            }

            foreach (var f in Directory.EnumerateFiles(Folder))
            {
                var m = Regex.Match(Path.GetFileName(f), @"^AlbionHub-Client-v(\d+\.\d+\.\d+)-setup\.exe(\.part)?$");
                if (m.Success && IsNewer(m.Groups[1].Value))
                {
                    continue;
                }

                try
                {
                    File.Delete(f);
                }
                catch
                {
                    // still open somewhere; try again next start
                }
            }
        }
        catch (Exception e)
        {
            Log.Debug(e, "AlbionHub update: cleanup");
        }
    }

    public static async Task<bool> RunAsync(Offer offer, Action<string> say)
    {
        if (offer is null || Interlocked.Exchange(ref _busy, 1) == 1)
        {
            return false;
        }

        try
        {
            var dir = Folder;
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"AlbionHub-Client-v{offer.Version}-setup.exe");
            RemoveOthers(dir, file);

            if (!await MatchesAsync(file, offer).ConfigureAwait(false))
            {
                say(string.Format(AlbionHubText.Get("AH_UPDATE_DOWNLOADING"), offer.Version));
                await DownloadAsync(offer, file, percent => say(string.Format(AlbionHubText.Get("AH_UPDATE_PROGRESS"), offer.Version, percent)))
                    .ConfigureAwait(false);
            }

            say(string.Format(AlbionHubText.Get("AH_UPDATE_INSTALLING"), offer.Version));
            Log.Information("AlbionHub update: starting the installer for {Version}", offer.Version);
            Process.Start(new ProcessStartInfo(file, InstallerArgs) { UseShellExecute = true });

            // leave, so the installer can replace the files; it opens the new version afterwards
            await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            Application.Current?.Dispatcher.Invoke(() => Application.Current.Shutdown());
            return true;
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub update to {Version} failed", offer.Version);
            say(AlbionHubText.Get("AH_UPDATE_FAILED"));
            Interlocked.Exchange(ref _busy, 0);
            return false;
        }
    }

    /// <summary>
    /// Downloads the installer to <c>file.part</c>, then checks its size and SHA-256. A slow or broken link may need
    /// more than one try: the .part file keeps what earlier tries got (also across restarts), and the next try asks
    /// only for the rest. A try stops when nothing arrives for <see cref="StallTimeout"/>; the whole download has no
    /// time limit (it used to stop after 30 minutes, too short below about 60 KB/s).
    /// </summary>
    internal static async Task DownloadAsync(Offer offer, string file, Action<int> percent = null)
    {
        var part = file + ".part";
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // the mirror first, then the site; the .part file carries over (the same bytes either way)
                var url = offer.Mirror != null && attempt <= MirrorTries ? offer.Mirror : offer.Url;
                await DownloadRestAsync(offer, url, part, percent).ConfigureAwait(false);
                break;
            }
            catch (Exception e) when (e is not InvalidDataException && attempt < 6 + (offer.Mirror != null ? MirrorTries : 0))
            {
                Log.Information("AlbionHub update: download try {Attempt} stopped ({Error}); trying again", attempt, e.Message);
                await Task.Delay(RetryDelay * attempt).ConfigureAwait(false);
            }
        }

        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            await using (var src = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true))
            {
                var buffer = new byte[1 << 16];
                int n;
                while ((n = await src.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buffer, 0, n);
                }
            }

            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(offer.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(part);
                throw new InvalidDataException("The installer's SHA-256 does not match");
            }
        }

        File.Move(part, file, true);
    }

    /// <summary>One try: asks for the bytes the .part file does not have yet and appends them.</summary>
    private static async Task DownloadRestAsync(Offer offer, string url, string part, Action<int> percent)
    {
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > offer.Size)
        {
            File.Delete(part);
            have = 0;
        }

        if (have == offer.Size)
        {
            return;
        }

        using var stall = new CancellationTokenSource(StallTimeout);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0)
        {
            req.Headers.Range = new RangeHeaderValue(have, null);
        }

        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
        if (res.StatusCode != HttpStatusCode.PartialContent)
        {
            have = 0; // the whole file came back: start over
        }
        else if (res.Content.Headers.ContentRange?.From != have)
        {
            File.Delete(part);
            throw new IOException("The server sent another part of the file than asked for");
        }

        var tooBig = false;
        await using (var src = await res.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false))
        await using (var dst = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, true))
        {
            var buffer = new byte[1 << 16];
            var total = have;
            var shown = -1;
            while (true)
            {
                stall.CancelAfter(StallTimeout);
                var n = await src.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                if (n == 0)
                {
                    break;
                }

                total += n;
                if (total > offer.Size)
                {
                    tooBig = true;
                    break;
                }

                await dst.WriteAsync(buffer.AsMemory(0, n), stall.Token).ConfigureAwait(false);
                var now = (int) (total * 100 / offer.Size);
                if (now != shown)
                {
                    shown = now;
                    percent?.Invoke(now);
                }
            }

            if (!tooBig && total < offer.Size)
            {
                throw new IOException($"Cut off at {total} of {offer.Size} bytes");
            }
        }

        if (tooBig)
        {
            File.Delete(part);
            throw new InvalidDataException("The installer is bigger than announced");
        }
    }

    private static async Task<bool> MatchesAsync(string file, Offer offer)
    {
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length != offer.Size)
            {
                return false;
            }

            await using var stream = File.OpenRead(file);
            var hash = await SHA256.HashDataAsync(stream).ConfigureAwait(false);
            return Convert.ToHexString(hash).Equals(offer.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void RemoveOthers(string dir, string keep)
    {
        foreach (var f in Directory.EnumerateFiles(dir))
        {
            if (string.Equals(f, keep, StringComparison.OrdinalIgnoreCase) || string.Equals(f, keep + ".part", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                File.Delete(f);
            }
            catch
            {
                // still open somewhere; try again next time
            }
        }
    }

    private static bool IsHex(string s)
    {
        foreach (var c in s)
        {
            if (!Uri.IsHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}
