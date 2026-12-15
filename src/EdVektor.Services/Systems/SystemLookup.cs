using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdVektor.Journal;
using EdVektor.Services.Edsm;

namespace EdVektor.Services.Systems;

/// <summary>What EDSM has on a system.</summary>
/// <param name="Known">EDSM has the system at all.</param>
/// <param name="Bodies">Stars and planets EDSM lists for it.</param>
/// <param name="BodiesWithDiscoverer">Of those, how many have a discoverer on record.</param>
/// <param name="BodyCount">How many bodies the system has in total, when EDSM knows (from a full scan).</param>
/// <param name="Discoverer">Who first discovered the main star (EDSM's "discovery"), when it is on record.</param>
/// <param name="Discovered">When that was.</param>
/// <param name="Url">The system's page on EDSM.</param>
public sealed record EdsmSystem(bool Known, int Bodies, int BodiesWithDiscoverer, int? BodyCount, string? Discoverer, DateTimeOffset? Discovered, string? Url);

/// <summary>What Spansh has on a system.</summary>
/// <param name="Known">Spansh has the system.</param>
/// <param name="BodyCount">The number of bodies Spansh says it has.</param>
/// <param name="Updated">When Spansh last got data for it.</param>
/// <param name="Factions">The minor factions present (from EDDN), null when Spansh gave none (or an older cached answer).</param>
/// <param name="ControllingFaction">The faction that controls the system.</param>
/// <param name="ControllingPower">The power that controls the system.</param>
public sealed record SpanshSystem(bool Known, int? BodyCount, DateTimeOffset? Updated,
    IReadOnlyList<SpanshFaction>? Factions = null, string? ControllingFaction = null, string? ControllingPower = null);

/// <summary>A minor faction in a system, as Spansh has it.</summary>
public sealed record SpanshFaction(string Name, string? Government = null, string? Allegiance = null);

/// <summary>One cached answer.</summary>
public sealed record Cached<T>(T Value, DateTimeOffset Asked);

/// <summary>
/// Looks up the systems of a route on EDSM and Spansh: whether the databases have them, how many bodies, and who
/// discovered them. Built to be gentle: one request at a time per service with a pause between, a ceiling per hour,
/// EDSM's rate limit headers honoured, a backoff when a service does not answer, and a cache that survives restarts.
/// </summary>
/// <remarks>
/// Only system names (EDSM) and system ids (Spansh) leave the PC. Both databases only know what commanders have
/// uploaded, so "not known" never means "nobody has been there". Every request is reported on the service's channel,
/// so the status bar counts it. Data © EDSM and Spansh.
/// </remarks>
public sealed class SystemLookup : IAsyncDisposable
{
    /// <summary>The shortest pause between two requests to the same service.</summary>
    public static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(1500);
    /// <summary>Our own ceiling per service and hour (EDSM documents 360 an hour).</summary>
    public const int PerHour = 300;
    /// <summary>EDSM and Spansh answers for known systems are kept a day.</summary>
    public static readonly TimeSpan KnownTtl = TimeSpan.FromHours(24);
    /// <summary>A system nobody knew a few hours ago may be known now.</summary>
    public static readonly TimeSpan UnknownTtl = TimeSpan.FromHours(6);
    /// <summary>A system that keeps failing is left alone until the app restarts.</summary>
    private const int GiveUpAfter = 3;
    /// <summary>Failures in a row (whatever the system) before the whole service is paused: it is probably down.</summary>
    private const int ServiceDownAfter = 3;
    private const int MaxSaved = 3000;

    private sealed class ServiceState(ServiceId id, IServiceReporter reporter)
    {
        public ServiceId Id { get; } = id;
        public IServiceReporter Reporter { get; } = reporter;
        public bool On;
        public DateTimeOffset NextAllowed;
        public TimeSpan Backoff = TimeSpan.FromSeconds(30);
        public readonly Queue<DateTimeOffset> Sent = new();
        public readonly Dictionary<string, int> Failed = [];
        /// <summary>A system that failed is asked again no sooner than this; the others go first.</summary>
        public readonly Dictionary<string, DateTimeOffset> RetryAt = [];
        public int Streak;
        public string? Asking;
    }

    private sealed record Saved(Dictionary<string, Cached<EdsmSystem>> Edsm, Dictionary<string, Cached<SpanshSystem>> Spansh);

    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly string? _cacheFile;
    private readonly object _lock = new();
    private readonly ServiceState _edsm, _spansh;
    private readonly Dictionary<string, Cached<EdsmSystem>> _edsmCache;
    private readonly Dictionary<string, Cached<SpanshSystem>> _spanshCache;
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task? _loop;
    private IReadOnlyList<RouteStop> _wanted = [];
    private RouteStop? _here;
    private bool _dirty;

    /// <param name="cacheFile">Where answers are kept between runs; null keeps them in memory only.</param>
    /// <param name="autoStart">Run the lookup loop (tests call <see cref="StepAsync"/> themselves).</param>
    public SystemLookup(HttpClient http, IServiceReporter edsm, IServiceReporter spansh, TimeProvider? time = null,
        string? cacheFile = null, bool autoStart = true)
    {
        _http = http;
        _time = time ?? TimeProvider.System;
        _cacheFile = cacheFile;
        _edsm = new ServiceState(ServiceId.Edsm, edsm);
        _spansh = new ServiceState(ServiceId.Spansh, spansh);
        (_edsmCache, _spanshCache) = Load(cacheFile, _time.GetUtcNow());
        if (autoStart) _loop = Task.Run(LoopAsync);
    }

    /// <summary>Raised (on a worker thread) after an answer came in or a lookup started or stopped.</summary>
    public event Action? Changed;

    /// <summary>"Look up systems on EDSM" and "Use Spansh for lookups" from Connections.</summary>
    public void Configure(ServiceConfig config)
    {
        lock (_lock)
        {
            _edsm.On = config.EdsmLookups;
            var spanshWas = _spansh.On;
            _spansh.On = config.SpanshLookups;
            // Spansh has no client of its own: the lookups are what makes it "connected".
            if (_spansh.On && !spanshWas) _spansh.Reporter.Connected();
            if (!_spansh.On && spanshWas) _spansh.Reporter.Disconnected();
        }
        _wake.Release();
        Changed?.Invoke();
    }

    public bool EdsmOn { get { lock (_lock) return _edsm.On; } }
    public bool SpanshOn { get { lock (_lock) return _spansh.On; } }

    /// <summary>The systems to look up, most wanted first (the next jumps). Replaces the earlier list.</summary>
    public void Want(IReadOnlyList<RouteStop> stops)
    {
        lock (_lock) _wanted = [.. stops];
        _wake.Release();
    }

    /// <summary>The system you are in: looked up before the route's systems. Null: none.</summary>
    public void WantHere(RouteStop? stop)
    {
        lock (_lock) _here = stop;
        _wake.Release();
    }

    /// <summary>
    /// Forgets what EDSM and Spansh said about a system (and earlier failures), so it is asked again: after scanning
    /// and uploading, to see whether the databases have it now.
    /// </summary>
    public void Refresh(RouteStop stop)
    {
        lock (_lock)
        {
            var e = EdsmKey(stop);
            _edsmCache.Remove(e);
            _edsm.Failed.Remove(e);
            _edsm.RetryAt.Remove(e);
            if (stop.SystemAddress is { } id)
            {
                var s = SpanshKey(id);
                _spanshCache.Remove(s);
                _spansh.Failed.Remove(s);
                _spansh.RetryAt.Remove(s);
            }
            _dirty = true;
        }
        _wake.Release();
        Changed?.Invoke();
    }

    /// <summary>When EDSM's answer for a system was received; null when there is none.</summary>
    public DateTimeOffset? EdsmAsked(RouteStop stop)
    {
        lock (_lock) return _edsmCache.TryGetValue(EdsmKey(stop), out var c) ? c.Asked : null;
    }

    /// <summary>What EDSM said about a system; null when it has not been asked (or the answer went stale).</summary>
    public EdsmSystem? Edsm(RouteStop stop)
    {
        lock (_lock) return Fresh(_edsmCache, EdsmKey(stop), e => e.Known);
    }

    /// <summary>What Spansh said about a system; null when it has not been asked.</summary>
    public SpanshSystem? Spansh(RouteStop stop)
    {
        lock (_lock) return stop.SystemAddress is { } id ? Fresh(_spanshCache, SpanshKey(id), s => s.Known) : null;
    }

    /// <summary>A lookup for this system is running now.</summary>
    public bool IsAsking(RouteStop stop)
    {
        lock (_lock)
            return _edsm.Asking == EdsmKey(stop) || stop.SystemAddress is { } id && _spansh.Asking == SpanshKey(id);
    }

    /// <summary>When the next request may go out, if a service is waiting (rate limit, backoff); null when not.</summary>
    public TimeSpan? Waiting
    {
        get
        {
            lock (_lock)
            {
                var now = _time.GetUtcNow();
                var waits = new[] { _edsm, _spansh }.Where(s => s.On && s.NextAllowed - now > Spacing).Select(s => s.NextAllowed - now).ToList();
                return waits.Count > 0 ? waits.Min() : null;
            }
        }
    }

    private static string EdsmKey(RouteStop stop) => stop.Name.ToLowerInvariant();
    private static string SpanshKey(long id) => id.ToString(CultureInfo.InvariantCulture);

    private T? Fresh<T>(Dictionary<string, Cached<T>> cache, string key, Func<T, bool> known) where T : class =>
        cache.TryGetValue(key, out var c) && IsFresh(c.Asked, known(c.Value)) ? c.Value : null;

    private bool IsFresh(DateTimeOffset asked, bool known) => _time.GetUtcNow() - asked < (known ? KnownTtl : UnknownTtl);

    // ---- The work ---------------------------------------------------------------------------------

    /// <summary>Starts at most one request per service: for the first wanted system without a fresh answer.</summary>
    /// <returns>True if anything was asked.</returns>
    internal async Task<bool> StepAsync(CancellationToken cancel = default)
    {
        var edsm = NextFor(_edsm, s => Fresh(_edsmCache, EdsmKey(s), e => e.Known) is null ? EdsmKey(s) : null);
        var spansh = NextFor(_spansh, s => s.SystemAddress is { } id && Fresh(_spanshCache, SpanshKey(id), x => x.Known) is null ? SpanshKey(id) : null);
        if (edsm is null && spansh is null) return false;
        Changed?.Invoke();
        var tasks = new List<Task>();
        if (edsm is { } e) tasks.Add(AskEdsmAsync(e, cancel));
        if (spansh is { } s) tasks.Add(AskSpanshAsync(s, cancel));
        await Task.WhenAll(tasks);
        Save();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Picks the next system for a service and books the request (pause, hourly count); null when none is due.</summary>
    private RouteStop? NextFor(ServiceState service, Func<RouteStop, string?> missingKey)
    {
        lock (_lock)
        {
            if (!service.On || service.Asking is not null) return null;
            var now = _time.GetUtcNow();
            if (now < service.NextAllowed) return null;
            while (service.Sent.Count > 0 && now - service.Sent.Peek() >= TimeSpan.FromHours(1)) service.Sent.Dequeue();
            if (service.Sent.Count >= PerHour) return null;
            foreach (var stop in _here is { } here ? [here, .. _wanted] : _wanted)
            {
                if (missingKey(stop) is not { } key) continue;
                if (service.Failed.GetValueOrDefault(key) >= GiveUpAfter) continue;
                if (service.RetryAt.TryGetValue(key, out var retry) && now < retry) continue;
                service.Asking = key;
                service.Sent.Enqueue(now);
                service.NextAllowed = now + Spacing;
                return stop;
            }
            return null;
        }
    }

    private async Task AskEdsmAsync(RouteStop stop, CancellationToken cancel)
    {
        var key = EdsmKey(stop);
        var url = $"{ServiceEndpoints.Edsm.Bodies}?systemName={Uri.EscapeDataString(stop.Name)}";
        var (status, body, headers) = await SendAsync(_edsm, () => new HttpRequestMessage(HttpMethod.Get, url), cancel);
        lock (_lock) _edsm.Asking = null;
        if (status is null) return;

        var now = _time.GetUtcNow();
        if (EdsmRules.RateLimitWait(headers.Remaining, headers.Reset, now, status == 429) is { } wait)
            lock (_lock) _edsm.NextAllowed = now + wait;
        if (status == 429)
        {
            _edsm.Reporter.Failed("EDSM asks for a pause (rate limit). Lookups wait.");
            return;
        }
        if (status != 200 || ParseEdsm(body!) is not { } info)
        {
            // 522: EDSM did not answer Cloudflare in time. It happens for some systems while others answer at once,
            // so the next systems are asked meanwhile.
            Fail(_edsm, key, $"EDSM did not answer for {stop.Name} (HTTP {status}).");
            return;
        }
        _edsm.Reporter.DataReceived(body!.Length);
        lock (_lock)
        {
            _edsmCache[key] = new Cached<EdsmSystem>(info, now);
            _edsm.Backoff = TimeSpan.FromSeconds(30);
            _edsm.Streak = 0;
            _dirty = true;
        }
    }

    private async Task AskSpanshAsync(RouteStop stop, CancellationToken cancel)
    {
        var key = SpanshKey(stop.SystemAddress!.Value);
        // The systems search, by exact name; the hit with the right id64 is the system. The same request Elite Nexus
        // used; GET /api/system/{id64} answered 500 in real use.
        var search = new JsonObject
        {
            ["filters"] = new JsonObject { ["name"] = new JsonObject { ["value"] = stop.Name } },
            ["sort"] = new JsonArray(),
            ["size"] = 10,
            ["page"] = 0,
        };
        var (status, body, _) = await SendAsync(_spansh, () => new HttpRequestMessage(HttpMethod.Post, ServiceEndpoints.Spansh.SystemSearch)
        {
            Content = new StringContent(search.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
        }, cancel);
        lock (_lock) _spansh.Asking = null;
        if (status is null) return;

        var info = status == 200 ? ParseSpanshSearch(body!, stop.SystemAddress, stop.Name) : null;
        if (info is null)
        {
            Fail(_spansh, key, $"Spansh did not answer for {stop.Name} (HTTP {status}).");
            return;
        }
        _spansh.Reporter.DataReceived(body!.Length);
        lock (_lock)
        {
            _spanshCache[key] = new Cached<SpanshSystem>(info, _time.GetUtcNow());
            _spansh.Backoff = TimeSpan.FromSeconds(30);
            _spansh.Streak = 0;
            _dirty = true;
        }
    }

    private readonly record struct RateHeaders(int? Remaining, long? Reset);

    private async Task<(int? Status, string? Body, RateHeaders Headers)> SendAsync(ServiceState service, Func<HttpRequestMessage> request, CancellationToken cancel)
    {
        service.Reporter.RequestSent();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var message = request();
            message.Headers.Accept.ParseAdd("application/json");
            using var response = await _http.SendAsync(message, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            int? remaining = response.Headers.TryGetValues("X-Rate-Limit-Remaining", out var r) && int.TryParse(r.FirstOrDefault(), out var rv) ? rv : null;
            long? reset = response.Headers.TryGetValues("X-Rate-Limit-Reset", out var s) && long.TryParse(s.FirstOrDefault(), out var sv) ? sv : null;
            return ((int)response.StatusCode, body, new RateHeaders(remaining, reset));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            var name = service.Id == ServiceId.Edsm ? "EDSM" : "Spansh";
            lock (_lock) service.Asking = null;
            Fail(service, null, $"{name} could not be reached: {ex.Message}");
            return (null, null, default);
        }
    }

    /// <summary>
    /// A lookup failed. The system waits (2, 4 min) and is given up after three tries, while the next systems are
    /// asked. Only when the service is unreachable, or several systems fail in a row, does the whole service pause.
    /// </summary>
    private void Fail(ServiceState service, string? key, string message)
    {
        service.Reporter.Failed(message);
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            service.Streak++;
            if (key is not null)
            {
                var count = service.Failed[key] = service.Failed.GetValueOrDefault(key) + 1;
                service.RetryAt[key] = now + TimeSpan.FromMinutes(2 * count);
            }
            if (key is null || service.Streak >= ServiceDownAfter)
            {
                service.NextAllowed = now + service.Backoff;
                service.Backoff = TimeSpan.FromTicks(Math.Min(service.Backoff.Ticks * 2, TimeSpan.FromMinutes(10).Ticks));
            }
        }
    }

    /// <summary>EDSM failed for this system three times: it is not asked again this session.</summary>
    public bool EdsmGaveUp(RouteStop stop)
    {
        lock (_lock) return _edsm.Failed.GetValueOrDefault(EdsmKey(stop)) >= GiveUpAfter;
    }

    /// <summary>Spansh failed for this system three times.</summary>
    public bool SpanshGaveUp(RouteStop stop)
    {
        lock (_lock) return stop.SystemAddress is { } id && _spansh.Failed.GetValueOrDefault(SpanshKey(id)) >= GiveUpAfter;
    }

    // ---- Answers ----------------------------------------------------------------------------------

    /// <summary>EDSM's api-system-v1/bodies answer. An unknown system comes back as [] or {}; null when it is not JSON.</summary>
    internal static EdsmSystem? ParseEdsm(string body)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(body); }
        catch (JsonException) { return null; }
        if (root is JsonArray || root is JsonObject { Count: 0 }) return new EdsmSystem(false, 0, 0, null, null, null, null);
        if (root is not JsonObject o || o["name"] is null) return null;

        var bodies = o["bodies"] as JsonArray ?? [];
        int listed = 0, withDiscoverer = 0;
        JsonObject? main = null;
        foreach (var b in bodies.OfType<JsonObject>())
        {
            var type = Str(b["type"]);
            if (type is not ("Star" or "Planet")) continue;
            listed++;
            if (Discoverer(b) is not null) withDiscoverer++;
            if (main is null && type == "Star" && (b["isMainStar"]?.GetValueKind() == JsonValueKind.True || Int(b["bodyId"]) == 0)) main = b;
        }
        main ??= bodies.OfType<JsonObject>().FirstOrDefault(b => Str(b["type"]) == "Star");
        var discoverer = main is null ? null : Discoverer(main);
        DateTimeOffset? when = main?["discovery"] is JsonObject d && Str(d["date"]) is { } ds && DateTimeOffset.TryParse(ds,
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt) ? dt : null;
        return new EdsmSystem(true, listed, withDiscoverer, Int(o["bodyCount"]), discoverer, discoverer is null ? null : when, Str(o["url"]));
    }

    /// <summary>Spansh's systems search answer: {"results": [...], "count": n}. The hit with the id64 (or else the
    /// exact name) is the system; no such hit means Spansh does not have it. Null when the answer is not readable.</summary>
    internal static SpanshSystem? ParseSpanshSearch(string body, long? id64, string name)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(body); }
        catch (JsonException) { return null; }
        if (root is not JsonObject o || o["results"] is not JsonArray results) return null;
        var hits = results.OfType<JsonObject>().ToList();
        var hit = id64 is { } id
            ? hits.FirstOrDefault(r => r["id64"] is JsonValue v && v.TryGetValue<long>(out var x) && x == id)
            : hits.FirstOrDefault(r => string.Equals(Str(r["name"]), name, StringComparison.OrdinalIgnoreCase));
        if (hit is null) return new SpanshSystem(false, null, null);
        DateTimeOffset? updated = Str(hit["updated_at"]) is { } u && DateTimeOffset.TryParse(u, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var t) ? t : null;
        return new SpanshSystem(true, Int(hit["body_count"]), updated, SpanshFactions(hit),
            NameOf(hit["controlling_minor_faction"]) ?? NameOf(hit["controlling_faction"]),
            NameOf(hit["controlling_power"]) ?? (hit["power"] is JsonArray ? null : NameOf(hit["power"])));
    }

    /// <summary>The minor factions of a Spansh system hit ("minor_faction_presences", or "factions"); null when it has none.</summary>
    private static List<SpanshFaction>? SpanshFactions(JsonObject hit)
    {
        if ((hit["minor_faction_presences"] ?? hit["factions"]) is not JsonArray list) return null;
        var factions = new List<SpanshFaction>();
        foreach (var f in list)
            if (NameOf(f) is { Length: > 0 } name)
                factions.Add(new SpanshFaction(name, f is JsonObject o ? Str(o["government"]) : null, f is JsonObject a ? Str(a["allegiance"]) : null));
        return factions;
    }

    /// <summary>A name given as a string or as an object with "name".</summary>
    private static string? NameOf(JsonNode? n) => n is JsonObject o ? Str(o["name"]) : Str(n);

    private static string? Discoverer(JsonObject body) =>
        body["discovery"] is JsonObject d && Str(d["commander"]) is { Length: > 0 } c ? c : null;

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<long>(out var l) ? (int)l
        : n is JsonValue d && d.TryGetValue<double>(out var x) ? (int)x : null;

    // ---- Cache file -------------------------------------------------------------------------------

    /// <summary>Forgets every kept answer and deletes the cache file (System › Storage). Systems are asked again.</summary>
    public void ClearCache()
    {
        lock (_lock)
        {
            _edsmCache.Clear();
            _spanshCache.Clear();
            _dirty = false;
            try { if (_cacheFile is not null && File.Exists(_cacheFile)) File.Delete(_cacheFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"System lookups: could not delete the cache: {ex.Message}");
            }
        }
        Changed?.Invoke();
    }

    private void Save()
    {
        if (_cacheFile is null) return;
        string text;
        lock (_lock)
        {
            if (!_dirty) return;
            _dirty = false;
            var saved = new Saved(
                _edsmCache.OrderByDescending(p => p.Value.Asked).Take(MaxSaved).ToDictionary(),
                _spanshCache.OrderByDescending(p => p.Value.Asked).Take(MaxSaved).ToDictionary());
            text = JsonSerializer.Serialize(saved);
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cacheFile)!);
            var tmp = _cacheFile + ".tmp";
            File.WriteAllText(tmp, text);
            File.Move(tmp, _cacheFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"System lookups: could not save the cache: {ex.Message}");
        }
    }

    private static (Dictionary<string, Cached<EdsmSystem>>, Dictionary<string, Cached<SpanshSystem>>) Load(string? file, DateTimeOffset now)
    {
        try
        {
            if (file is not null && File.Exists(file) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(file)) is { } saved)
                return (
                    (saved.Edsm ?? []).Where(p => now - p.Value.Asked < (p.Value.Value.Known ? KnownTtl : UnknownTtl)).ToDictionary(),
                    (saved.Spansh ?? []).Where(p => now - p.Value.Asked < (p.Value.Value.Known ? KnownTtl : UnknownTtl)).ToDictionary());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return ([], []);
    }

    private async Task LoopAsync()
    {
        var token = _stop.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await _wake.WaitAsync(TimeSpan.FromMilliseconds(500), token);
                while (await StepAsync(token)) { }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"System lookups: {ex}");
                try { await Task.Delay(TimeSpan.FromSeconds(30), token); } catch (OperationCanceledException) { break; }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_loop is not null) try { await _loop; } catch (OperationCanceledException) { }
        Save();
        _stop.Dispose();
    }
}
