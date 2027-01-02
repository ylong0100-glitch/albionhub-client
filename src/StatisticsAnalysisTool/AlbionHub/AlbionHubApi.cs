using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// The site's client API (albionhub.cn/api/client/*): linking (device code, then a token), who the token belongs to,
/// the switches, uploads. Certificates are checked; the system proxy is used.
/// </summary>
public sealed class AlbionHubApi
{
    private readonly AlbionHubSettings _settings;
    private readonly HttpClient _http;

    /// <summary>The AlbionHub part's own version (the site compares it); the release tag ah-vX.Y.Z must match.</summary>
    public const string ModuleVersion = "1.0.11";

    public static string Version => ModuleVersion;

    /// <summary>The SAT version this build is based on.</summary>
    public static string BaseVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
            return string.IsNullOrEmpty(v) ? "?" : v;
        }
    }

    public AlbionHubApi(AlbionHubSettings settings)
    {
        _settings = settings;
        var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"AlbionHubClient/{Version} (SAT {BaseVersion}; Windows)");
    }

    private string Url(string path) => _settings.SiteUrl.TrimEnd('/') + path;

    public sealed record Answer(int Status, JsonNode Body)
    {
        public bool Ok => Status is >= 200 and < 300;

        public string Error => Str("error") ?? string.Empty;

        /// <summary>A top-level string field, or null (also when the body is not a JSON object).</summary>
        public string Str(string name) => Body is JsonObject o && o[name] is JsonValue v && v.TryGetValue(out string s) ? s : null;

        public int? Int(string name)
        {
            if (Body is not JsonObject o || o[name] is not JsonValue v)
            {
                return null;
            }

            if (v.TryGetValue(out int i))
            {
                return i;
            }

            return v.TryGetValue(out double d) && d is >= int.MinValue and <= int.MaxValue ? (int) d : null;
        }

        /// <summary>A top-level true or false, or null.</summary>
        public bool? Flag(string name) => Body is JsonObject o && o[name] is JsonValue v && v.TryGetValue(out bool b) ? b : null;

        public bool? Bool(string obj, string name) => Body is JsonObject o && o[obj] is JsonObject inner && inner[name] is JsonValue v && v.TryGetValue(out bool b) ? b : null;

        public string Str(string obj, string name) => Body is JsonObject o && o[obj] is JsonObject inner && inner[name] is JsonValue v && v.TryGetValue(out string s) ? s : null;

        public long? Long(string obj, string name)
        {
            if (Body is not JsonObject o || o[obj] is not JsonObject inner || inner[name] is not JsonValue v)
            {
                return null;
            }

            if (v.TryGetValue(out long l))
            {
                return l;
            }

            return v.TryGetValue(out double d) && d is >= 0 and <= long.MaxValue ? (long) d : null;
        }
    }

    private async Task<Answer> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        try
        {
            using (req)
            using (var res = await _http.SendAsync(req, ct).ConfigureAwait(false))
            {
                var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                JsonNode body = null;
                try
                {
                    body = JsonNode.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
                }
                catch (JsonException)
                {
                    // not JSON (a proxy's error page)
                }

                return new Answer((int) res.StatusCode, body);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // the 30 second timeout
            return new Answer(0, null);
        }
        catch (HttpRequestException)
        {
            return new Answer(0, null);
        }
    }

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private HttpRequestMessage Authed(HttpMethod method, string path, string token)
    {
        var req = new HttpRequestMessage(method, Url(path));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    /// <summary>Step 1 of linking: a device code to poll with and the short code the player confirms on /link.</summary>
    public Task<Answer> StartLinkAsync(CancellationToken ct)
    {
        var device = Environment.MachineName;
        var req = new HttpRequestMessage(HttpMethod.Post, Url("/api/client/device"))
        {
            Content = Json(new { ver = Version, device })
        };
        return SendAsync(req, ct);
    }

    /// <summary>Step 2: 400 authorization_pending until the player answers, then the token (once).</summary>
    public Task<Answer> PollTokenAsync(string deviceCode, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, Url("/api/client/token")) { Content = Json(new { device_code = deviceCode }) };
        return SendAsync(req, ct);
    }

    public Task<Answer> MeAsync(string token, CancellationToken ct) => SendAsync(Authed(HttpMethod.Get, "/api/client/v1/me", token), ct);

    public Task<Answer> ConfigAsync(CancellationToken ct) => SendAsync(new HttpRequestMessage(HttpMethod.Get, Url("/api/client/v1/config")), ct);

    public Task<Answer> RevokeAsync(string token, CancellationToken ct) => SendAsync(Authed(HttpMethod.Delete, "/api/client/v1/token", token), ct);

    /// <summary>我的数据: one batch of the player's own play numbers (PlayStats), the JSON already gzipped.</summary>
    public Task<Answer> StatsAsync(string token, byte[] gzippedJson, CancellationToken ct)
    {
        var req = Authed(HttpMethod.Post, "/api/client/v1/stats", token);
        var content = new ByteArrayContent(gzippedJson);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        content.Headers.ContentEncoding.Add("gzip");
        req.Content = content;
        return SendAsync(req, ct);
    }

    /// <summary>私人数据, the account's switch: the same one as on the site.</summary>
    public Task<Answer> PrivateAsync(string token, bool on, CancellationToken ct)
    {
        var req = Authed(HttpMethod.Post, "/api/client/v1/private", token);
        req.Content = Json(new Dictionary<string, bool> { ["private"] = on });
        return SendAsync(req, ct);
    }

    /// <summary>Market orders for the public prices from a client without an account: no token. The JSON already gzipped.</summary>
    public Task<Answer> OpenAsync(byte[] gzippedJson, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, Url("/api/client/v1/public"));
        var content = new ByteArrayContent(gzippedJson);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        content.Headers.ContentEncoding.Add("gzip");
        req.Content = content;
        return SendAsync(req, ct);
    }

    /// <summary>Market prices of these items (Asia server), for the crafting page, the item window and the price alerts: no token.</summary>
    public Task<Answer> PricesAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        return SendAsync(new HttpRequestMessage(HttpMethod.Get, Url("/api/client/v1/prices?ids=" + string.Join(',', ids.Select(id => Uri.EscapeDataString(id))))), ct);
    }

    /// <summary>One upload: the JSON already gzipped.</summary>
    public Task<Answer> UploadAsync(string token, byte[] gzippedJson, CancellationToken ct)
    {
        var req = Authed(HttpMethod.Post, "/api/client/v1/upload", token);
        var content = new ByteArrayContent(gzippedJson);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        content.Headers.ContentEncoding.Add("gzip");
        req.Content = content;
        return SendAsync(req, ct);
    }
}
