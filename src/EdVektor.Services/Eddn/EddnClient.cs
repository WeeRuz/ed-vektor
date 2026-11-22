using System.Text.Json.Nodes;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace EdVektor.Services.Eddn;

/// <summary>
/// Shares the commander's live exploration data with EDDN (when "Share my data" is on and not paused), and
/// follows the live feed (when "Receive the live feed" is on, see <see cref="EddnListener"/>).
/// Spansh, Inara, EDSM and other sites read EDDN, so sharing is also how Spansh gets the data.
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
    private readonly Func<IServiceReporter, EddnListener?> _listenerFactory;
    private EddnListener? _listener;
    private bool _listening;

    /// <param name="autoStart">Run the send loop (tests drive <see cref="SendNextAsync"/> themselves).</param>
    /// <param name="stateFile">Where unsent messages are kept between runs; null keeps them in memory only.</param>
    /// <param name="listener">Makes the feed listener (tests pass one that makes none).</param>
    public EddnClient(HttpClient http, IServiceReporter reporter, TimeProvider? time = null, bool autoStart = true, string? stateFile = null,
        Func<IServiceReporter, EddnListener?>? listener = null)
    {
        _listenerFactory = listener ?? (r => new EddnListener(r));
        _http = http;
        _reporter = reporter;
        _time = time ?? TimeProvider.System;
        _stateFile = stateFile;
        LoadQueue();
        if (autoStart) _loop = Task.Run(LoopAsync);
    }

    public ServiceId Id => ServiceId.Eddn;

    public int Queued { get { lock (_lock) return _queue.Count; } }

    /// <summary>The live feed, while it runs.</summary>
    public EddnListener? Listener => _listener;

    /// <summary>A message from the live feed (schema, envelope), on the feed's thread. Raised only while the feed is on.</summary>
    public event Action<string, JsonObject>? FeedMessage;

    private void OnFeed(string schema, JsonObject message) => FeedMessage?.Invoke(schema, message);

    public void Configure(ServiceConfig config)
    {
        _software = config.Software;
        _forceTest = config.EddnForceTest;
        var sending = config.EddnSending;
        // Sharing switched off: nothing is sent or kept. (Pausing only stops the live feed.)
        if (!sending)
        {
            lock (_lock) _queue.Clear();
            _reporter.Queued(0);
        }
        if (sending && !_sending)
        {
            _forbidden = 0;
            _wake.Release();
        }
        _sending = sending;

        var listening = config.EddnListening;
        if (listening != _listening)
        {
            _listening = listening;
            if (listening)
            {
                _listener = _listenerFactory(_reporter);
                if (_listener is not null) _listener.MessageReceived += OnFeed;
            }
            else if (_listener is { } old)
            {
                old.MessageReceived -= OnFeed;
                _listener = null;
                _ = old.DisposeAsync().AsTask();
            }
        }

        // Ready as soon as sharing is on; the feed reports Connected itself when its first message arrives.
        if (sending) _reporter.Connected();
        else if (!listening) _reporter.Disconnected();
    }

    /// <summary>FSS signals waiting to be sent as one message for their system (fsssignaldiscovered/1).</summary>
    private readonly List<LiveEvent> _signals = [];

    public void OnLiveEvents(IReadOnlyList<LiveEvent> events)
    {
        if (!_sending) return;
        var added = false;
        void Enqueue(EddnMessage? message)
        {
            if (message is null) return;
            lock (_lock)
            {
                if (_queue.Count >= MaxQueue) _queue.Dequeue();
                _queue.Enqueue(message);
            }
            added = true;
        }
        void FlushSignals()
        {
            Enqueue(EddnMessages.Signals(_signals, _software, _forceTest));
            _signals.Clear();
        }
        foreach (var raw in events)
        {
            // The FSS reports signals one event at a time, right after the jump: they go as one message per system.
            if (raw.Name == "FSSSignalDiscovered")
            {
                if (_signals.Count > 0 && JsonTools.Long(_signals[0].Data, "SystemAddress") != JsonTools.Long(raw.Data, "SystemAddress")) FlushSignals();
                _signals.Add(raw);
                continue;
            }
            if (_signals.Count > 0) FlushSignals();
            Enqueue(EddnMessages.Build(WithCompanion(raw), _software, _forceTest));
        }
        if (!added) return;
        _reporter.Queued(Queued);
        _wake.Release();
    }

    /// <summary>NavRoute, Market, Outfitting and Shipyard carry their data in a companion file: read it in (the file is written with the event).</summary>
    private static LiveEvent WithCompanion(LiveEvent ev)
    {
        var file = ev.Name switch
        {
            "NavRoute" when ev.Data["Route"] is null => "NavRoute.json",
            "Market" when ev.Data["Items"] is null => "Market.json",
            "Outfitting" when ev.Data["Items"] is null => "Outfitting.json",
            "Shipyard" when ev.Data["PriceList"] is null => "Shipyard.json",
            _ => null,
        };
        if (file is null || ev.Folder.Length == 0) return ev;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (Edsm.EdsmRules.ReadCompanion(ev.Folder, file, ev.Data) is { } full) return ev with { Data = full };
            Thread.Sleep(200);
        }
        return ev;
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
            _reporter.Uploaded(1);
            return true;
        }
        if (code is 408 or >= 500)
        {
            Retry($"EDDN answered {code}; trying again later.");
            return false;
        }

        // 400 (invalid), 403 (refused), 413 (too big), 426 (outdated schema): never retried.
        Remove(message);
        _reporter.Rejected(1, $"{message.Schema} message refused ({code}): {Reason(body)}");
        if (code == 403 && ++_forbidden >= 3)
        {
            // Probably refusing this software: stop until the settings change.
            _sending = false;
            lock (_lock) _queue.Clear();
            _reporter.Queued(0);
            _reporter.Failed("EDDN refused three messages in a row (403), so sharing has stopped. Switch it off and on to try again.");
        }
        return true;
    }

    /// <summary>The gateway's answer, cut to something that fits in a tooltip.</summary>
    internal static string Reason(string body)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(body, @"\s+", " ").Trim();
        if (text.Length == 0) return "no reason given";
        return text.Length > 300 ? text[..300] + "…" : text;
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
        _reporter.Queued(Queued);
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
        if (_listener is { } listener) await listener.DisposeAsync();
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
