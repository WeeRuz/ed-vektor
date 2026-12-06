using System.Text.Json.Nodes;

namespace EdVektor.Services.Edsm;

/// <summary>
/// Sends the live journal to EDSM (when "Sync my journal to EDSM" is on with a name and key), the way EDSM
/// asks for it: events unmodified plus six transient fields, in batches that never mix game versions, without
/// the events on EDSM's discard list.
/// </summary>
/// <remarks>
/// Batches go out after a jump, docking or session change, after 10 s without new events, 60 s after the oldest
/// waiting event, or at 100 events. Every request and answer is logged in Connections (key masked).
/// Only the Live galaxy (game 4.x), never beta, never as crew in someone else's ship. EDSM ignores events it has
/// already stored (msgnum 101/103), so another tool sending the same journal does no harm.
/// The last event EDSM accepted is saved (edsm-sync.json). When the app starts, everything after it in the journal
/// is sent (<see cref="ICatchUpClient"/>), so nothing is lost when the app was closed or the game ran without it.
/// When sync is first switched on, it starts from that moment; switching it off forgets the place.
/// </remarks>
public sealed class EdsmClient : IServiceClient, ICatchUpClient
{
    private const int BatchSize = 100;
    private const int MaxPending = 5000;
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);
    /// <summary>A steady trickle of events (scanning, docking chatter) never leaves 10 s of quiet: send anyway after this.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DiscardRefresh = TimeSpan.FromHours(6);

    private sealed record Pending(string GameVersion, string GameBuild, JsonObject Event, JournalMark? Mark);

    private readonly HttpClient _http;
    private readonly IServiceReporter _reporter;
    private readonly TimeProvider _time;
    private readonly List<Pending> _pending = [];
    private readonly object _lock = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task? _loop;

    private volatile EdsmCredentials? _credentials;
    private SoftwareIdentity _software = SoftwareIdentity.Create(null);
    private IReadOnlySet<string> _discard = EdsmRules.DefaultDiscard;
    private DateTimeOffset _discardFetched = DateTimeOffset.MinValue;
    private DateTimeOffset _lastAdded;
    private DateTimeOffset _firstWaiting;
    private bool _urgent;
    private bool _blocked;
    private DateTimeOffset _retryAt;
    private TimeSpan _backoff = TimeSpan.FromSeconds(30);
    private readonly string? _stateFile;
    private JournalMark? _mark;

    /// <param name="autoStart">Run the send loop (tests call <see cref="FlushAsync"/> themselves).</param>
    /// <param name="stateFile">Where the last sent event is remembered; null keeps it in memory only.</param>
    public EdsmClient(HttpClient http, IServiceReporter reporter, TimeProvider? time = null, bool autoStart = true, string? stateFile = null)
    {
        _http = http;
        _reporter = reporter;
        _time = time ?? TimeProvider.System;
        _stateFile = stateFile;
        _mark = LoadMark(stateFile);
        if (autoStart) _loop = Task.Run(LoopAsync);
    }

    public ServiceId Id => ServiceId.Edsm;

    public int PendingCount { get { lock (_lock) return _pending.Count; } }

    public void Configure(ServiceConfig config)
    {
        _software = config.Software;
        var credentials = config.EdsmSync;
        if (credentials == _credentials) return;
        _credentials = credentials;
        _blocked = false;
        _retryAt = default;
        if (credentials is null)
        {
            lock (_lock) _pending.Clear();
            _reporter.Queued(0);
            SaveMark(null);
            _reporter.Disconnected();
        }
        else
        {
            // Switched on for the first time: start from now, not from years of history.
            if (_mark is null) SaveMark(new JournalMark(null, 0, _time.GetUtcNow()));
            _reporter.Connected();
            _wake.Release();
        }
    }

    /// <summary>The last event EDSM has from this app (null while sync is off).</summary>
    public JournalMark? ResumeAfter => _credentials is null ? null : _mark;

    /// <summary>What happened while the app was closed: queued and sent at once.</summary>
    public void OnCatchUp(IReadOnlyList<LiveEvent> events)
    {
        if (_credentials is null) return;
        Enqueue(events);
        lock (_lock) _urgent = _pending.Count > 0;
        _wake.Release();
    }

    public void OnLiveEvents(IReadOnlyList<LiveEvent> events)
    {
        if (_credentials is null) return;
        if (Enqueue(events)) _wake.Release();
    }

    /// <summary>Queues what EDSM wants; true if one of the events should go out at once.</summary>
    private bool Enqueue(IReadOnlyList<LiveEvent> events)
    {
        var urgent = false;
        lock (_lock)
        {
            foreach (var ev in events)
            {
                var ctx = ev.Context;
                if (!ctx.CanShare || ctx.IsBeta || !ctx.IsLiveGalaxy) continue;
                if (EdsmRules.IsDiscarded(_discard, ev.Name)) continue;
                var data = ev.Data;
                if (EdsmRules.CompanionFile(ev.Name, data) is { } file && EdsmRules.ReadCompanion(ev.Folder, file, data) is { } full)
                    data = full;
                if (_pending.Count == 0) _firstWaiting = _time.GetUtcNow();
                if (_pending.Count >= MaxPending) _pending.RemoveAt(0);
                _pending.Add(new Pending(ctx.GameVersion, ctx.GameBuild, EdsmRules.WithTransientFields(data, ctx), ev.Mark));
                urgent |= EdsmRules.Urgent.Contains(ev.Name);
            }
            _lastAdded = _time.GetUtcNow();
            _urgent |= urgent;
        }
        _reporter.Queued(PendingCount);
        return urgent;
    }

    public async Task<ConnectionCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (_credentials is not { } c) return new ConnectionCheck(false, "Sync is off or the name or key is missing.");
        // get-credits always needs the key (ranks do not, for public profiles), so it proves the key works.
        var url = $"https://www.edsm.net/api-commander-v1/get-credits?commanderName={Uri.EscapeDataString(c.CommanderName)}&apiKey={Uri.EscapeDataString(c.ApiKey)}";
        try
        {
            _reporter.RequestSent();
            using var response = await _http.GetAsync(url, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            _reporter.DataReceived(body.Length, 0);
            var (outcome, text) = EdsmRules.Classify((int)response.StatusCode, body);
            return outcome switch
            {
                EdsmOutcome.Done => new ConnectionCheck(true, $"EDSM accepted the key for CMDR {c.CommanderName}."),
                EdsmOutcome.BadCredentials => new ConnectionCheck(false, "EDSM does not know this commander name and key together. Check both on EDSM."),
                _ => new ConnectionCheck(false, text),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new ConnectionCheck(false, "EDSM could not be reached: " + ex.Message);
        }
    }

    /// <summary>Sends what is due. <paramref name="force"/> sends everything pending now.</summary>
    internal async Task FlushAsync(bool force = false, CancellationToken cancel = default)
    {
        if (_credentials is not { } credentials || _blocked) return;
        await RefreshDiscardAsync(cancel);
        while (true)
        {
            List<Pending> batch;
            lock (_lock)
            {
                var now = _time.GetUtcNow();
                if (_pending.Count == 0 || now < _retryAt) return;
                var due = force || _urgent || _pending.Count >= BatchSize || now - _lastAdded >= Quiet || now - _firstWaiting >= MaxWait;
                if (!due) return;
                // One game version and build per request.
                var first = _pending[0];
                batch = _pending.TakeWhile(p => p.GameVersion == first.GameVersion && p.GameBuild == first.GameBuild)
                    .Take(BatchSize).ToList();
            }

            var ok = await SendAsync(credentials, batch, cancel);
            if (ok && batch.LastOrDefault(p => p.Mark is not null)?.Mark is { } reached) SaveMark(reached);
            lock (_lock)
            {
                if (ok)
                {
                    _pending.RemoveRange(0, Math.Min(batch.Count, _pending.Count));
                    if (_pending.Count == 0) _urgent = false;
                    else _firstWaiting = _time.GetUtcNow();
                }
            }
            if (ok) _reporter.Queued(PendingCount);
            if (!ok) return;
        }
    }

    private async Task<bool> SendAsync(EdsmCredentials c, List<Pending> batch, CancellationToken cancel)
    {
        var message = new JsonArray(batch.Select(p => (JsonNode)p.Event.DeepClone()).ToArray()).ToJsonString();
        var fields = new Dictionary<string, string>
        {
            ["commanderName"] = c.CommanderName,
            ["apiKey"] = c.ApiKey,
            ["fromSoftware"] = _software.Name,
            ["fromSoftwareVersion"] = _software.Version,
            ["fromGameVersion"] = batch[0].GameVersion,
            ["fromGameBuild"] = batch[0].GameBuild,
            ["message"] = message,
        };
        using var form = new FormUrlEncodedContent(fields);
        _reporter.RequestSent();
        int status;
        string body;
        int? remaining = null;
        long? reset = null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await _http.PostAsync(ServiceEndpoints.Edsm.Journal, form, timeout.Token);
            status = (int)response.StatusCode;
            body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (response.Headers.TryGetValues("X-Rate-Limit-Remaining", out var r) && int.TryParse(r.FirstOrDefault(), out var rv)) remaining = rv;
            if (response.Headers.TryGetValues("X-Rate-Limit-Reset", out var s) && long.TryParse(s.FirstOrDefault(), out var sv)) reset = sv;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            _reporter.Note($"POST api-journal-v1 · {batch.Count} events · no answer: {ex.Message}");
            Backoff($"EDSM could not be reached: {ex.Message}");
            return false;
        }

        // What went out and what EDSM said, for Connections (the key is masked).
        _reporter.Exchange(EdsmRules.RequestText(fields), status, body);
        _reporter.Note(EdsmRules.Summary(batch.Select(p => p.Event["event"]?.GetValue<string>() ?? "?").ToList(), status, body));

        var (outcome, text) = EdsmRules.Classify(status, body);
        var now = _time.GetUtcNow();
        if (EdsmRules.RateLimitWait(remaining, reset, now, outcome == EdsmOutcome.RateLimited) is { } wait)
            _retryAt = now + wait;

        switch (outcome)
        {
            case EdsmOutcome.Done:
                _backoff = TimeSpan.FromSeconds(30);
                _reporter.Uploaded(batch.Count);
                return true;
            case EdsmOutcome.BadBatch:
                _reporter.Rejected(batch.Count, text);
                return true;
            case EdsmOutcome.BadCredentials:
            case EdsmOutcome.SoftwareRejected:
                // Sending again would fail the same way: wait for the user to change the settings.
                _blocked = true;
                _reporter.Failed(text);
                return false;
            case EdsmOutcome.RateLimited:
                _reporter.Failed(text);
                return false;
            default:
                Backoff(text);
                return false;
        }
    }

    private void Backoff(string message)
    {
        _reporter.Failed(message);
        _retryAt = _time.GetUtcNow() + _backoff;
        _backoff = TimeSpan.FromTicks(Math.Min(_backoff.Ticks * 2, TimeSpan.FromMinutes(10).Ticks));
    }

    /// <summary>The last event EDSM has, as saved; null if none (or unreadable).</summary>
    public JournalMark? Mark => _mark;

    private void SaveMark(JournalMark? mark)
    {
        _mark = mark;
        if (_stateFile is null) return;
        try
        {
            if (mark is null)
            {
                File.Delete(_stateFile);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
            var tmp = _stateFile + ".tmp";
            File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(mark));
            File.Move(tmp, _stateFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"EDSM: could not save the sync position: {ex.Message}");
        }
    }

    private static JournalMark? LoadMark(string? file)
    {
        if (file is null || !File.Exists(file)) return null;
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<JournalMark>(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>EDSM's list of unwanted events changes now and then: fetched at start and every 6 hours.</summary>
    private async Task RefreshDiscardAsync(CancellationToken cancel)
    {
        var now = _time.GetUtcNow();
        if (now - _discardFetched < DiscardRefresh) return;
        _discardFetched = now;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var body = await _http.GetStringAsync(ServiceEndpoints.Edsm.Discard, timeout.Token);
            if (JsonNode.Parse(body) is JsonArray list)
            {
                var names = list.Select(n => n?.GetValue<string>()).OfType<string>().ToHashSet();
                if (names.Count > 0) _discard = names;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            // Keep the list we have; try again in an hour.
            _discardFetched = now - DiscardRefresh + TimeSpan.FromHours(1);
        }
    }

    private async Task LoopAsync()
    {
        var token = _stop.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await _wake.WaitAsync(TimeSpan.FromSeconds(2), token);
                await FlushAsync(cancel: token);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"EDSM: {ex}");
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
        // One last try for what is waiting (a jump just before closing), briefly.
        if (_credentials is not null)
        {
            using var last = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await FlushAsync(force: true, last.Token); } catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException) { }
        }
        _stop.Dispose();
    }
}
