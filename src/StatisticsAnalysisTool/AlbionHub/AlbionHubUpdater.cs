using Serilog;
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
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
    public sealed record Offer(string Version, string Url, string Sha256, long Size);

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

        if (!IsNewer(version)
            || string.IsNullOrEmpty(url) || !AlbionHubSettings.IsAllowedSite(url)
            || sha256 is not { Length: 64 } || !IsHex(sha256)
            || size <= 0 || size > MaxBytes)
        {
            return null;
        }

        return new Offer(version, url, sha256, size);
    }

    public static bool IsNewer(string version)
    {
        return Version.TryParse(version, out var other)
               && Version.TryParse(AlbionHubApi.Version, out var have)
               && have < other;
    }

    /// <summary>Downloads, checks and starts the installer, then closes this program. False when nothing was started.</summary>
    private static string Folder => Path.Combine(Path.GetTempPath(), "AlbionHubClient-update");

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
                var m = Regex.Match(Path.GetFileName(f), @"^AlbionHub-Client-v(\d+\.\d+\.\d+)-setup\.exe$");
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
                await DownloadAsync(offer, file).ConfigureAwait(false);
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

    private static async Task DownloadAsync(Offer offer, string file)
    {
        var part = file + ".part";
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        using var res = await Http.GetAsync(offer.Url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();

        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            await using (var src = await res.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false))
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
            {
                var buffer = new byte[1 << 16];
                long total = 0;
                int n;
                while ((n = await src.ReadAsync(buffer, cts.Token).ConfigureAwait(false)) > 0)
                {
                    total += n;
                    if (total > offer.Size)
                    {
                        throw new InvalidDataException("The installer is bigger than announced");
                    }

                    hash.AppendData(buffer, 0, n);
                    await dst.WriteAsync(buffer.AsMemory(0, n), cts.Token).ConfigureAwait(false);
                }

                if (total != offer.Size)
                {
                    throw new InvalidDataException($"Got {total} bytes, expected {offer.Size}");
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

    /// <summary>An installer downloaded before (the program was closed before it ran) is used again when it checks out.</summary>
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
            if (string.Equals(f, keep, StringComparison.OrdinalIgnoreCase))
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
