using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace EdVektor.Services.Eddn;

/// <summary>
/// Shares the commander's live exploration data with EDDN (when "Share my data" is on and not paused).
/// Spansh, Inara, EDSM and other sites read EDDN, so this is also how Spansh gets the data.
/// </summary>
/// <remarks>
/// One message per request, gzip-compressed, one at a time with 400 ms between them (EDDN's etiquette).
/// 400/403/413/426 are never retried; network trouble, 408 and 5xx are retried after a minute or more.
/// Messages older than a day are dropped. What is unsent when the app closes is saved (eddn-queue.json) and sent
/// at the next start. EDDN only wants data as it happens, so the journal history is never sent here.
/// </remarks>
public sealed class EddnClient : IServiceClient
{
    private static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    private const int MaxQueue = 2000;

    private readonly HttpClient _http;
    private readonly IServiceReporter _reporter;
    private readonly TimeProvider _time;
    private readonly Queue<EddnMessage> _queue = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task? _loop;
    private readonly object _lock = new();

    private volatile bool _sending;
    private bool _forceTest;
    private SoftwareIdentity _software = SoftwareIdentity.Create(null);
    private DateTimeOffset _retryAt;
    private TimeSpan _backoff = TimeSpan.FromMinutes(1);
    private int _forbidden;
    private readonly string? _stateFile;

    /// <param name="autoStart">Run the send loop (tests drive <see cref="SendNextAsync"/> themselves).</param>
    /// <param name="stateFile">Where unsent messages are kept between runs; null keeps them in memory only.</param>
    public EddnClient(HttpClient http, IServiceReporter reporter, TimeProvider? time = null, bool autoStart = true, string? stateFile = null)
    {
        _http = http;
        _reporter = reporter;
        _time = time ?? TimeProvider.System;
        _stateFile = stateFile;
        LoadQueue();
        if (autoStart) _loop = Task.Run(LoopAsync);
    }

    public ServiceId Id => ServiceId.Eddn;

    public int Queued { get { lock (_lock) return _queue.Count; } }

    public void Configure(ServiceConfig config)
    {
        _software = config.Software;
        _forceTest = config.EddnForceTest;
        var sending = config.EddnSending;
        if (!sending) lock (_lock) _queue.Clear();
        if (sending == _sending) return;
        _sending = sending;
        if (sending)
        {
            _forbidden = 0;
            _reporter.Connected();
            _wake.Release();
        }
        else
        {
            // Paused or switched off: nothing is sent or kept.
            lock (_lock) _queue.Clear();
            _reporter.Disconnected();
        }
    }

    public void OnLiveEvents(IReadOnlyList<LiveEvent> events)
    {
        if (!_sending) return;
        var added = false;
        foreach (var ev in events)
        {
            if (EddnMessages.Build(ev, _software, _forceTest) is not { } message) continue;
            lock (_lock)
            {
                if (_queue.Count >= MaxQueue) _queue.Dequeue();
                _queue.Enqueue(message);
            }
            added = true;
        }
        if (added) _wake.Release();
    }

    /// <summary>EDDN has no accounts, so there is nothing to check beyond being switched on.</summary>
    public Task<ConnectionCheck> CheckAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConnectionCheck(_sending, _sending ? "Sharing is on. EDDN has no account to check." : "Sharing is off."));

    /// <summary>Sends the oldest queued message. False when there is nothing to send now.</summary>
    internal async Task<bool> SendNextAsync(CancellationToken cancel = default)
    {
        EddnMessage? message;
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            while (_queue.TryPeek(out var old) && now - old.Created > MaxAge) _queue.Dequeue();
            if (!_sending || now < _retryAt || !_queue.TryPeek(out message)) return false;
        }

        var json = message.Envelope.ToJsonString();
        using var request = new HttpRequestMessage(HttpMethod.Post, ServiceEndpoints.Eddn.Upload) { Content = Gzip(json) };
        _reporter.RequestSent();
        HttpStatusCode? status = null;
        string body = "";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await _http.SendAsync(request, timeout.Token);
            status = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            Retry($"EDDN could not be reached: {ex.Message}");
            return false;
        }

        var code = (int)status!.Value;
        if (code is >= 200 and < 300)
        {
            Remove(message);
            _backoff = TimeSpan.FromMinutes(1);
            _forbidden = 0;
            _reporter.DataReceived(0, 0);
            return true;
        }
        if (code is 408 or >= 500)
        {
            Retry($"EDDN answered {code}; trying again later.");
            return false;
        }

        // 400 (invalid), 403 (refused), 413 (too big), 426 (outdated schema): never retried.
        Remove(message);
        var detail = body.Length > 200 ? body[..200] : body;
        _reporter.Failed($"EDDN refused a {message.Schema} message ({code}): {detail.Trim()}");
        if (code == 403 && ++_forbidden >= 3)
        {
            // Probably refusing this software: stop until the settings change.
            _sending = false;
            lock (_lock) _queue.Clear();
        }
        return true;
    }

    private void Retry(string message)
    {
        _reporter.Failed(message);
        var jitter = TimeSpan.FromSeconds(Random.Shared.Next(0, 15));
        _retryAt = _time.GetUtcNow() + _backoff + jitter;
        _backoff = TimeSpan.FromTicks(Math.Min(_backoff.Ticks * 2, TimeSpan.FromMinutes(15).Ticks));
    }

    private void Remove(EddnMessage message)
    {
        lock (_lock)
            if (_queue.TryPeek(out var head) && ReferenceEquals(head, message)) _queue.Dequeue();
    }

    private static ByteArrayContent Gzip(string json)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes(json));
        var content = new ByteArrayContent(buffer.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        content.Headers.ContentEncoding.Add("gzip");
        return content;
    }

    private async Task LoopAsync()
    {
        var token = _stop.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (await SendNextAsync(token))
                {
                    await Task.Delay(Spacing, token);
                    continue;
                }
                // Nothing to do now: wait for new messages, or until a retry is due.
                await _wake.WaitAsync(TimeSpan.FromSeconds(15), token);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"EDDN: {ex}");
                try { await Task.Delay(TimeSpan.FromSeconds(30), token); } catch (OperationCanceledException) { break; }
            }
        }
    }

    private int _disposed;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _stop.Cancel();
        if (_loop is not null) try { await _loop; } catch (OperationCanceledException) { }
        SaveQueue();
        _stop.Dispose();
    }

    private sealed record Saved(string Schema, string Envelope, DateTimeOffset Created);

    private void SaveQueue()
    {
        if (_stateFile is null) return;
        try
        {
            List<Saved> items;
            lock (_lock) items = _queue.Select(m => new Saved(m.Schema, m.Envelope.ToJsonString(), m.Created)).ToList();
            if (items.Count == 0)
            {
                File.Delete(_stateFile);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
            File.WriteAllText(_stateFile, System.Text.Json.JsonSerializer.Serialize(items));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"EDDN: could not save the queue: {ex.Message}");
        }
    }

    private void LoadQueue()
    {
        if (_stateFile is null || !File.Exists(_stateFile)) return;
        try
        {
            var items = System.Text.Json.JsonSerializer.Deserialize<List<Saved>>(File.ReadAllText(_stateFile)) ?? [];
            var now = _time.GetUtcNow();
            foreach (var item in items.Where(i => now - i.Created <= MaxAge))
                if (System.Text.Json.Nodes.JsonNode.Parse(item.Envelope) is System.Text.Json.Nodes.JsonObject envelope)
                    _queue.Enqueue(new EddnMessage(item.Schema, envelope, item.Created));
            File.Delete(_stateFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine($"EDDN: could not read the saved queue: {ex.Message}");
        }
    }
}
