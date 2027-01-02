using Serilog;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// AlbionHub settings, kept apart from SAT's own (%LOCALAPPDATA%\AlbionHubClient\albionhub.json). The upload token is never in
/// that file: it sits in token.bin, encrypted for this Windows user with DPAPI, so a copied settings folder or a SAT
/// backup carries no token.
/// </summary>
public sealed class AlbionHubSettings
{
    public const string DefaultSite = "https://albionhub.cn";

    public string SiteUrl { get; set; } = DefaultSite;

    /// <summary>Linked to no account: the market orders seen go to the site's public prices, without a name (on by default).</summary>
    public bool ShareOpen { get; set; } = true;

    /// <summary>The player has opened the AlbionHub page, which says so, since that began (1.0.8).</summary>
    public bool ShareOpenSeen { get; set; }

    /// <summary>私人数据: the market orders seen stay with the account (on by default).</summary>
    public bool Private { get; set; } = true;

    /// <summary>私人数据 was set through the account at least once (1.0.8): from then on the site's switch is the only one.</summary>
    public bool PrivateFromSite { get; set; }

    public bool UploadScans { get; set; } = true;

    public bool UploadTrades { get; set; } = true;

    /// <summary>我的数据: fame, silver, dungeons, gathering and fights, only for the account (PlayStats).</summary>
    public bool UploadStats { get; set; } = true;

    /// <summary>Crafting page: what a grown animal is counted with. "": the market price, "plain" / "nurtured": raised by oneself.</summary>
    public string AnimalCost { get; set; } = string.Empty;

    /// <summary>尊享特权: sales tax 4% instead of 8% in the 投资账本.</summary>
    public bool Premium { get; set; } = true;

    /// <summary>The account name the token belongs to (shown while offline).</summary>
    public string LinkedName { get; set; } = string.Empty;

    /// <summary>ALBIONHUB_CLIENT_HOME moves settings and token elsewhere (tests, a portable copy).</summary>
    internal static string Dir => Environment.GetEnvironmentVariable("ALBIONHUB_CLIENT_HOME") is { Length: > 0 } home
        ? home
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlbionHubClient");
    private static string FilePath => Path.Combine(Dir, "albionhub.json");
    private static string TokenPath => Path.Combine(Dir, "token.bin");
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AlbionHubClient/token/v1");

    /// <summary>Settings kept in memory only (tests).</summary>
    internal bool InMemory { get; init; }

    public static AlbionHubSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AlbionHubSettings>(File.ReadAllText(FilePath)) ?? new AlbionHubSettings();
                // only our own site, over HTTPS (a settings file edited by someone else must not send uploads elsewhere)
                if (!IsAllowedSite(s.SiteUrl))
                {
                    s.SiteUrl = DefaultSite;
                }

                return s;
            }
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub settings could not be read; using defaults");
        }

        return new AlbionHubSettings();
    }

    public static bool IsAllowedSite(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var u)
               && ((u.Scheme == Uri.UriSchemeHttps && (u.Host == "albionhub.cn" || u.Host == "www.albionhub.cn"))
                   || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));
    }

    public void Save()
    {
        if (InMemory)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub settings could not be saved");
        }
    }

    public string ReadToken()
    {
        if (InMemory)
        {
            return _token;
        }

        try
        {
            if (!File.Exists(TokenPath))
            {
                return string.Empty;
            }

            var plain = ProtectedData.Unprotect(File.ReadAllBytes(TokenPath), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub token could not be read");
            return string.Empty;
        }
    }

    private string _token = string.Empty;

    public void WriteToken(string token)
    {
        if (InMemory)
        {
            _token = token ?? string.Empty;
            return;
        }

        try
        {
            Directory.CreateDirectory(Dir);
            if (string.IsNullOrEmpty(token))
            {
                File.Delete(TokenPath);
                return;
            }

            File.WriteAllBytes(TokenPath, ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub token could not be saved");
        }
    }
}
