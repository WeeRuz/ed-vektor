using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdVektor.Journal.Engineering;
using EdVektor.Services.Edsm;

namespace EdVektor.Services.Inara;

/// <summary>
/// Keeps the commander's Inara profile up to date (when "Sync my commander profile to Inara" is on with a key).
/// Send only: credits, ranks, reputation, ships and loadouts, materials, cargo, location, the flight log and missions.
/// </summary>
/// <remarks>
/// <para>Nothing goes out while playing. The events are collected (a newer "set" replaces the older one, "add" events
/// such as jumps are all kept) and sent as one batch when the commander quits the game (the journal's Shutdown),
/// if that session lasted more than 5 minutes of game time and the last batch went at least 5 minutes of game time
/// earlier. Otherwise the events wait for the next quit, so restarting the game cannot spam Inara.</para>
/// <para>Only the Live galaxy, never beta, never as crew in someone else's ship. Everything waiting is saved
/// (inara-sync.json), so nothing is lost when the app closes. If Inara is down the batch is tried 3 times, with
/// a growing pause; after that it waits for the next quit (or the next start of the app). A refused key stops
/// sending until the settings change.</para>
/// </remarks>
public sealed class InaraClient : IServiceClient
{
    /// <summary>Shortest session, and shortest time between two batches, in game time.</summary>
    public static readonly TimeSpan MinSession = TimeSpan.FromMinutes(5);
    /// <summary>Tries per batch before it waits for the next quit.</summary>
    public const int MaxAttempts = 3;
    /// <summary>Most events in one request; a long session is split into a few requests sent one after another.</summary>
    public const int RequestSize = 1000;
    /// <summary>Most "add" events kept while waiting (a very long trip).</summary>
    public const int MaxPending = 20_000;

    private readonly HttpClient _http;
    private readonly IServiceReporter _reporter;
    private readonly TimeProvider _time;
    private readonly string? _stateFile;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task? _loop;
    private readonly EngineeringTracker _engineering = new();

    private InaraState _state;
    private volatile InaraCredentials? _credentials;
    private SoftwareIdentity _software = SoftwareIdentity.Create(null);
    private bool _sendWanted;
    private bool _blocked;
    private bool _dirty;
    private int _attempts;
    private DateTimeOffset _retryAt;

    /// <param name="autoStart">Run the send loop (tests call <see cref="FlushAsync"/> themselves).</param>
    /// <param name="stateFile">Where waiting events are kept; null keeps them in memory only.</param>
    public InaraClient(HttpClient http, IServiceReporter reporter, TimeProvider? time = null, bool autoStart = true, string? stateFile = null)
    {
        _http = http;
        _reporter = reporter;
        _time = time ?? TimeProvider.System;
        _stateFile = stateFile;
        _state = Load(stateFile);
        if (autoStart) _loop = Task.Run(LoopAsync);
    }

    public ServiceId Id => ServiceId.Inara;

    /// <summary>Events collected for the next batch (not yet sealed).</summary>
    public int PendingCount { get { lock (_lock) return _state.Set.Count + _state.Add.Count; } }

    /// <summary>Events in sealed batches waiting to go out.</summary>
    public int OutboxCount { get { lock (_lock) return _state.Outbox.Sum(b => b.Events.Count); } }

    public void Configure(ServiceConfig config)
    {
        _software = config.Software;
        var credentials = config.InaraSync;
        if (credentials == _credentials) return;
        _credentials = credentials;
        _blocked = false;
        _attempts = 0;
        _retryAt = default;
        if (credentials is null)
        {
            // Switched off: forget what was waiting. A missing key alone keeps it.
            if (!config.InaraSyncWanted)
            {
                lock (_lock) _state = new InaraState();
                Save();
                _reporter.Queued(0);
            }
            _reporter.Disconnected();
            return;
        }
        _reporter.Connected();
        lock (_lock)
        {
            // Left over from a failed try or a closed app: send it now.
            if (_state.Outbox.Count > 0) _sendWanted = true;
        }
        ReportQueue();
        _wake.Release();
    }

    public void OnLiveEvents(IReadOnlyList<LiveEvent> events)
    {
        if (_credentials is null) return;
        var seal = false;
        lock (_lock)
        {
            foreach (var ev in events)
            {
                var ctx = ev.Context;
                if (ev.Name == "Shutdown")
                {
                    seal |= OnShutdown(ev.Timestamp);
                    continue;
                }
                if (!ctx.CanShare || ctx.IsBeta || !ctx.IsLiveGalaxy) continue;

                // Another commander on this computer: their events are a batch of their own.
                if (!string.Equals(ctx.Commander, _state.Commander, StringComparison.Ordinal))
                {
                    if (_state.Set.Count + _state.Add.Count > 0) SealLocked(ev.Timestamp, markSent: false);
                    _state.Commander = ctx.Commander;
                    _state.SessionStart = null;
                }
                _state.Fid = ctx.Fid ?? _state.Fid;
                if (ev.Name == "LoadGame" || _state.SessionStart is null) _state.SessionStart = ev.Timestamp;

                Collect(ev);
            }
        }
        ReportQueue();
        if (seal) _wake.Release();
    }

    /// <summary>The game was quit: seal what was collected when the session was long enough. Under the lock.</summary>
    private bool OnShutdown(DateTimeOffset at)
    {
        var start = _state.SessionStart;
        _state.SessionStart = null;
        _dirty = true;
        if (start is null || at - start.Value <= MinSession) return false;
        if (_state.LastSent is { } last && at - last < MinSession) return false;
        if (_state.Set.Count + _state.Add.Count == 0) return false;
        SealLocked(at, markSent: true);
        _sendWanted = true;
        _attempts = 0;
        _retryAt = default;
        return true;
    }

    private void Collect(LiveEvent ev)
    {
        var data = ev.Data;
        if (EdsmRules.CompanionFile(ev.Name, data) is { } file && EdsmRules.ReadCompanion(ev.Folder, file, data) is { } full)
            data = full;

        // Materials and engineers: the engineering tracker follows every change; the newest list is kept.
        if (EngineeringTracker.Events.Contains(ev.Name)
            && _engineering.Observe(ev.Name, ev.Timestamp, JsonSerializer.SerializeToElement(data)))
        {
            if (_engineering.MaterialsListed is not null) Put(InaraRules.Materials(_engineering.Materials, ev.Timestamp));
            if (ev.Name == "EngineerProgress")
                foreach (var engineer in _engineering.Engineers.Values) Put(InaraRules.Engineer(engineer, ev.Timestamp));
        }

        if (!InaraRules.Events.Contains(ev.Name)) return;
        foreach (var e in InaraRules.Map(ev.Name, ev.Timestamp, data, ev.Context, _state.Ship)) Put(e);
        _state.Ship = InaraRules.ShipAfter(ev.Name, data, _state.Ship);
    }

    private void Put(InaraEvent e)
    {
        _dirty = true;
        if (e.Key is null)
        {
            if (_state.Add.Count >= MaxPending) _state.Add.RemoveAt(0);
            _state.Add.Add(e.Event);
            return;
        }
        // Ranks come from Rank (value) and Progress (progress): keep both parts.
        if (e.Key.StartsWith("rank:", StringComparison.Ordinal)
            && _state.Set.TryGetValue(e.Key, out var old) && old["eventData"] is JsonObject oldData && e.Event["eventData"] is JsonObject newData)
        {
            foreach (var (k, v) in oldData)
                if (!newData.ContainsKey(k)) newData[k] = v?.DeepClone();
        }
        _state.Set[e.Key] = e.Event;
    }

    /// <summary>Moves the collected events into a batch for the outbox, oldest first. Under the lock.</summary>
    private void SealLocked(DateTimeOffset at, bool markSent)
    {
        var events = _state.Set.Values.Concat(_state.Add)
            .OrderBy(e => (string?)e["eventTimestamp"], StringComparer.Ordinal)
            .ToList();
        if (events.Count > 0 && _state.Commander is { Length: > 0 } commander)
            _state.Outbox.Add(new InaraBatch { Commander = commander, Fid = _state.Fid, Events = events });
        _state.Set.Clear();
        _state.Add.Clear();
        if (markSent) _state.LastSent = at;
        _dirty = true;
    }

    public async Task<ConnectionCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (_credentials is not { } c) return new ConnectionCheck(false, "Sync is off or the API key is missing.");
        string commander;
        lock (_lock) commander = _state.Commander ?? "";
        var body = InaraRules.Request(c.ApiKey, commander, null, c.IsBeingDeveloped, _software.Version,
        [
            new JsonObject
            {
                ["eventName"] = "getCommanderProfile",
                ["eventTimestamp"] = _time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
                ["eventData"] = new JsonObject(),
            },
        ]);
        try
        {
            _reporter.RequestSent();
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(ServiceEndpoints.Inara.Api, content, cancellationToken);
            var answer = await response.Content.ReadAsStringAsync(cancellationToken);
            _reporter.DataReceived(answer.Length, 0);
            var result = InaraRules.Classify((int)response.StatusCode, answer, 1);
            return result.Outcome switch
            {
                InaraOutcome.Done => new ConnectionCheck(true, result.UserName is { } user ? $"Inara accepted the key for {user}." : "Inara accepted the key."),
                InaraOutcome.Refused => new ConnectionCheck(false, "Inara refused the key: " + result.Reason),
                _ => new ConnectionCheck(false, result.Reason),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new ConnectionCheck(false, "Inara could not be reached: " + ex.Message);
        }
    }

    /// <summary>Sends the outbox when a quit asked for it. Saves the waiting events when they changed.</summary>
    internal async Task FlushAsync(CancellationToken cancel = default)
    {
        try
        {
            if (_credentials is not { } credentials || _blocked) return;
            while (true)
            {
                InaraBatch batch;
                List<JsonObject> part;
                lock (_lock)
                {
                    if (!_sendWanted || _state.Outbox.Count == 0 || _time.GetUtcNow() < _retryAt)
                    {
                        if (_state.Outbox.Count == 0) _sendWanted = false;
                        return;
                    }
                    // Inara ignores events older than 30 days: drop them rather than send them.
                    var oldest = _time.GetUtcNow() - InaraRules.MaxAge;
                    batch = _state.Outbox[0];
                    batch.Events.RemoveAll(e => DateTimeOffset.TryParse((string?)e["eventTimestamp"], out var t) && t < oldest);
                    if (batch.Events.Count == 0)
                    {
                        _state.Outbox.RemoveAt(0);
                        _dirty = true;
                        continue;
                    }
                    part = batch.Events.Take(RequestSize).ToList();
                }

                var ok = await SendAsync(credentials, batch, part, cancel);
                lock (_lock)
                {
                    if (ok)
                    {
                        batch.Events.RemoveRange(0, Math.Min(part.Count, batch.Events.Count));
                        if (batch.Events.Count == 0) _state.Outbox.Remove(batch);
                        _dirty = true;
                    }
                }
                ReportQueue();
                if (!ok) return;
            }
        }
        finally
        {
            Save();
        }
    }

    private async Task<bool> SendAsync(InaraCredentials c, InaraBatch batch, List<JsonObject> events, CancellationToken cancel)
    {
        var body = InaraRules.Request(c.ApiKey, batch.Commander, batch.Fid, c.IsBeingDeveloped, _software.Version, events);
        _reporter.RequestSent();
        int status;
        string answer;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(ServiceEndpoints.Inara.Api, content, timeout.Token);
            status = (int)response.StatusCode;
            answer = await response.Content.ReadAsStringAsync(timeout.Token);
            _reporter.DataReceived(answer.Length, 0);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            Failed($"Inara could not be reached: {ex.Message}");
            return false;
        }

        _reporter.Exchange(InaraRules.Request(null, batch.Commander, batch.Fid, c.IsBeingDeveloped, _software.Version, events), status, answer);
        var result = InaraRules.Classify(status, answer, events.Count);
        switch (result.Outcome)
        {
            case InaraOutcome.Done:
                _attempts = 0;
                if (result.Accepted > 0) _reporter.Uploaded(result.Accepted);
                if (result.Rejected > 0) _reporter.Rejected(result.Rejected, result.Reason);
                return true;
            case InaraOutcome.Refused:
                // The same key fails the same way: wait for the user to change the settings. The batch is kept.
                _blocked = true;
                _reporter.Failed("Inara refused the key: " + result.Reason);
                return false;
            default:
                Failed(result.Reason);
                return false;
        }
    }

    /// <summary>A failed try: wait 30 s, then 2 min; after the third, wait for the next quit or app start.</summary>
    private void Failed(string message)
    {
        _attempts++;
        if (_attempts >= MaxAttempts)
        {
            lock (_lock) _sendWanted = false;
            _attempts = 0;
            _reporter.Failed($"{message} Gave up after {MaxAttempts} tries; the data is kept and sent after your next session.");
            return;
        }
        _reporter.Failed(message);
        _retryAt = _time.GetUtcNow() + TimeSpan.FromSeconds(30 * Math.Pow(4, _attempts - 1));
    }

    private void ReportQueue()
    {
        int count;
        lock (_lock) count = _state.Set.Count + _state.Add.Count + _state.Outbox.Sum(b => b.Events.Count);
        _reporter.Queued(count);
    }

    // ---- State on disk ------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    /// <summary>Writes the waiting events when they changed (off the UI thread).</summary>
    private void Save()
    {
        if (_stateFile is null) return;
        string text;
        lock (_lock)
        {
            if (!_dirty) return;
            _dirty = false;
            text = JsonSerializer.Serialize(_state, Json);
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
            var tmp = _stateFile + ".tmp";
            File.WriteAllText(tmp, text);
            File.Move(tmp, _stateFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Inara: could not save the waiting events: {ex.Message}");
        }
    }

    private static InaraState Load(string? file)
    {
        if (file is null || !File.Exists(file)) return new InaraState();
        try
        {
            return JsonSerializer.Deserialize<InaraState>(File.ReadAllText(file), Json)?.Normalize() ?? new InaraState();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new InaraState();
        }
    }

    private async Task LoopAsync()
    {
        var token = _stop.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await _wake.WaitAsync(TimeSpan.FromSeconds(30), token);
                await FlushAsync(token);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Inara: {ex}");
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
        Save();
        _stop.Dispose();
    }
}

/// <summary>What waits for Inara, as saved in inara-sync.json.</summary>
public sealed class InaraState
{
    public string? Commander { get; set; }
    public string? Fid { get; set; }
    public InaraShip? Ship { get; set; }
    /// <summary>When this game session began (game time); null between sessions.</summary>
    public DateTimeOffset? SessionStart { get; set; }
    /// <summary>When the last batch was sealed for sending (game time).</summary>
    public DateTimeOffset? LastSent { get; set; }
    /// <summary>"Set" events by key: only the newest of each.</summary>
    public Dictionary<string, JsonObject> Set { get; set; } = [];
    /// <summary>"Add" events (jumps, docking, missions), oldest first.</summary>
    public List<JsonObject> Add { get; set; } = [];
    /// <summary>Sealed batches waiting to go out.</summary>
    public List<InaraBatch> Outbox { get; set; } = [];

    public InaraState Normalize()
    {
        Set ??= [];
        Add ??= [];
        Outbox ??= [];
        Outbox.RemoveAll(b => b is null || b.Events is null || string.IsNullOrEmpty(b.Commander));
        return this;
    }
}

/// <summary>One commander's events, sent together.</summary>
public sealed class InaraBatch
{
    public string Commander { get; set; } = "";
    public string? Fid { get; set; }
    public List<JsonObject> Events { get; set; } = [];
}
