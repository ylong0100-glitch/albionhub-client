using Serilog;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// Rows wait here and go up two seconds after the last page of the market window was read (ten at most; a trade at once),
/// one request per character and 私人数据 setting, gzipped. Open rows come from a client that is linked to no account: they go
/// to the site's public prices without a token, and carry nothing but the order itself (OpenRow).
/// Network or server trouble: tried again later, waiting longer each time (up to 10 minutes).
/// A batch the site refuses (4xx) is dropped so it cannot block the rest. A rejected token (401) unlinks the client. The
/// queue keeps at most 20,000 rows and drops the oldest.
/// </summary>
public sealed class UploadQueue
{
    private const int MaxRows = 20000;
    private const int BatchRows = 2000;
    private readonly AlbionHubApi _api;
    private readonly AlbionHubSettings _settings;
    private readonly AlbionHubStatus _status;
    private readonly object _lock = new();
    private readonly LinkedList<Queued> _rows = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly SemaphoreSlim _sending = new(1, 1);
    private CancellationTokenSource _cts;
    private DateTime _notBefore = DateTime.MinValue;
    private DateTime _first = DateTime.MinValue;
    private DateTime _due = DateTime.MaxValue;
    private int _failures;

    /// <summary>Private is fixed when the row is taken: switching 私人数据 later never makes an earlier row public.</summary>
    private sealed class Queued
    {
        public CharInfo Char { get; init; }
        public bool Private { get; init; }
        public JsonObject Row { get; init; }
        public bool IsTrade { get; init; }
        public bool Open { get; init; }
    }

    /// <summary>All that leaves the computer without an account: the item, its quality, the market, the side, price, units and time.</summary>
    internal static readonly string[] OpenFields = ["k", "item", "q", "city", "side", "price", "amount", "at"];

    internal static JsonObject OpenRow(JsonObject row)
    {
        var open = new JsonObject();
        foreach (var name in OpenFields)
        {
            open[name] = row[name]?.DeepClone();
        }

        return open;
    }

    public sealed record CharInfo(string Id, string Name, string Guild);

    /// <summary>Called when the site rejects the token.</summary>
    public Action Unlinked { get; set; }

    public UploadQueue(AlbionHubApi api, AlbionHubSettings settings, AlbionHubStatus status)
    {
        _api = api;
        _settings = settings;
        _status = status;
    }

    public void Add(IEnumerable<JsonObject> rows, CharInfo who, bool isTrade, bool isPrivate) =>
        Add(rows.Select(r => new Queued { Char = who, Private = isPrivate, Row = r, IsTrade = isTrade }).ToList(), isTrade);

    /// <summary>Market orders of a client that is linked to no account.</summary>
    public void AddOpen(IEnumerable<JsonObject> rows) => Add(rows.Select(r => new Queued { Row = OpenRow(r), Open = true }).ToList(), false);

    private void Add(List<Queued> rows, bool atOnce)
    {
        lock (_lock)
        {
            foreach (var r in rows)
            {
                _rows.AddLast(r);
            }

            while (_rows.Count > MaxRows)
            {
                _rows.RemoveFirst();
            }

            _status.Waiting = _rows.Count;
            if (rows.Count == 0)
            {
                return;
            }

            // two seconds after the last page, ten after the first
            var now = DateTime.UtcNow;
            _first = _due == DateTime.MaxValue ? now : _first;
            var due = now.AddSeconds(2);
            _due = atOnce ? now : due < _first.AddSeconds(10) ? due : _first.AddSeconds(10);
        }

        _wake.Release();
    }

    private TimeSpan UntilDue()
    {
        lock (_lock)
        {
            var next = _due > _notBefore ? _due : _notBefore;
            var left = _rows.Count == 0 || _due == DateTime.MaxValue ? TimeSpan.FromSeconds(15) : next - DateTime.UtcNow;
            return left < TimeSpan.Zero ? TimeSpan.Zero : left > TimeSpan.FromSeconds(15) ? TimeSpan.FromSeconds(15) : left;
        }
    }

    /// <summary>Sharing was turned off: what still waits stays here.</summary>
    public void DropOpen()
    {
        lock (_lock)
        {
            Remove(n => n.Open);
        }
    }

    private void Remove(Func<Queued, bool> which)
    {
        for (var node = _rows.First; node != null;)
        {
            var next = node.Next;
            if (which(node.Value))
            {
                _rows.Remove(node);
            }

            node = next;
        }

        _status.Waiting = _rows.Count;
    }

    public void Clear()
    {
        lock (_lock)
        {
            _rows.Clear();
            _due = DateTime.MaxValue;
            _status.Waiting = 0;
        }
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => LoopAsync(_cts.Token));
    }

    /// <summary>Closing: send what waits (up to the time given), then stop. Runs on the thread pool, so the UI thread
    /// waiting here cannot block the upload's own continuations.</summary>
    public void Stop(TimeSpan wait)
    {
        _cts?.Cancel();
        try
        {
            using var flush = new CancellationTokenSource(wait);
            Task.Run(() => FlushAsync(flush.Token)).Wait(wait);
        }
        catch
        {
            // closing: what did not go up is dropped
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _wake.WaitAsync(UntilDue(), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (UntilDue() > TimeSpan.Zero)
            {
                continue;
            }

            try
            {
                await FlushAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                Log.Warning(e, "AlbionHub upload failed");
            }
        }
    }

    private async Task FlushAsync(CancellationToken ct)
    {
        var token = _settings.ReadToken();

        await _sending.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                List<LinkedListNode<Queued>> batch;
                lock (_lock)
                {
                    if (string.IsNullOrEmpty(token))
                    {
                        // an account's rows never go up without it
                        Remove(n => !n.Open);
                    }

                    if (_rows.First == null)
                    {
                        _due = DateTime.MaxValue;
                        _status.Waiting = 0;
                        return;
                    }

                    // one character (and one 私人数据 setting) per request
                    var first = _rows.First.Value;
                    batch = new List<LinkedListNode<Queued>>();
                    for (var node = _rows.First; node != null && batch.Count < BatchRows; node = node.Next)
                    {
                        if (node.Value.Open == first.Open && node.Value.Char == first.Char && node.Value.Private == first.Private)
                        {
                            batch.Add(node);
                        }
                    }
                }

                var open = batch[0].Value.Open;
                var answer = open
                    ? await _api.OpenAsync(PackOpen(batch.Select(n => n.Value.Row)), ct).ConfigureAwait(false)
                    : await _api.UploadAsync(token, Pack(batch), ct).ConfigureAwait(false);
                if (answer.Ok)
                {
                    Drop(batch);
                    _failures = 0;
                    _status.ScansSent += batch.Count(n => !n.Value.IsTrade);
                    _status.TradesSent += batch.Count(n => n.Value.IsTrade);
                    _status.LastUpload = DateTime.UtcNow;
                    _status.Message = string.Empty;
                    continue;
                }

                if (answer.Status == 401 && !open)
                {
                    Clear();
                    Unlinked?.Invoke();
                    return;
                }

                if (answer.Status == 429)
                {
                    _notBefore = DateTime.UtcNow.AddSeconds(Math.Clamp(answer.Int("retry_after") ?? 60, 5, 3600));
                    _status.Message = AlbionHubText.Get("AH_MSG_SLOW");
                    return;
                }

                if (answer.Status == 426)
                {
                    // this version is below the site's minimum: stop taking rows until the player updates
                    Clear();
                    _status.ScansOff = true;
                    _status.TradesOff = true;
                    _status.Message = AlbionHubText.Get("AH_TOO_OLD");
                    return;
                }

                if (answer.Status is >= 400 and < 500)
                {
                    // the site will never take this batch (wrong server, malformed …): drop it, keep the rest moving
                    Log.Warning("AlbionHub upload refused: {Status} {Error}", answer.Status, answer.Error);
                    _status.Message = answer.Status == 403 ? AlbionHubText.Get("AH_MSG_REGION") : _status.Message;
                    Drop(batch);
                    continue;
                }

                _failures++;
                _notBefore = DateTime.UtcNow.AddSeconds(Math.Min(600, 15 * Math.Pow(2, Math.Min(_failures, 6))));
                _status.Message = answer.Status == 0 ? AlbionHubText.Get("AH_MSG_OFFLINE") : $"{AlbionHubText.Get("AH_MSG_SERVER")} ({answer.Status})";
                return;
            }
        }
        finally
        {
            _sending.Release();
        }
    }

    private void Drop(List<LinkedListNode<Queued>> batch)
    {
        lock (_lock)
        {
            foreach (var node in batch)
            {
                // Clear() or the 20,000 cap may have removed it already
                if (node.List == _rows)
                {
                    _rows.Remove(node);
                }
            }

            _status.Waiting = _rows.Count;
        }
    }

    private byte[] Pack(List<LinkedListNode<Queued>> batch)
    {
        var first = batch[0].Value;
        var who = first.Char;
        var body = new JsonObject
        {
            ["v"] = 1,
            ["server"] = "asia",
            ["client"] = AlbionHubApi.Version,
            ["private"] = first.Private,
            ["premium"] = _settings.Premium,
            ["char"] = who == null ? null : new JsonObject { ["id"] = who.Id, ["name"] = who.Name, ["guild"] = who.Guild },
            // a node belongs to one parent: clone, so a batch that has to be sent again can be packed again
            ["batch"] = new JsonArray(batch.Select(n => (JsonNode) n.Value.Row.DeepClone()).ToArray()),
        };
        return Zip(body);
    }

    /// <summary>What a client without an account sends: no character, no computer name, no number of this installation.</summary>
    internal static byte[] PackOpen(IEnumerable<JsonObject> rows) => Zip(new JsonObject
    {
        ["v"] = 1,
        ["server"] = "asia",
        ["batch"] = new JsonArray(rows.Select(r => (JsonNode) r.DeepClone()).ToArray()),
    });

    private static byte[] Zip(JsonObject body)
    {
        var json = Encoding.UTF8.GetBytes(body.ToJsonString());
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, true))
        {
            gz.Write(json, 0, json.Length);
        }

        return ms.ToArray();
    }
}
