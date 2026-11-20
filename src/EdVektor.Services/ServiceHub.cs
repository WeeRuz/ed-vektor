using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using EdVektor.Journal;

namespace EdVektor.Services;

/// <summary>
/// Holds the service clients and feeds them: settings when they change, live journal events as they come.
/// A service without a client still gets its state reported, so the status bar can say what is set up.
/// </summary>
/// <remarks>
/// Journal lines are read and parsed on a worker thread, never on the caller's. The history only builds up
/// the game state (where the commander is, which game version); it is never passed to a client.
/// </remarks>
public sealed class ServiceHub : IAsyncDisposable
{
    private abstract record Work;
    private sealed record History(IReadOnlyList<JournalEntry> Entries) : Work;
    private sealed record Live(IReadOnlyList<JournalEntry> Entries) : Work;

    private readonly Dictionary<ServiceId, IServiceReporter> _reporters;
    private readonly Dictionary<ServiceId, IServiceClient> _clients = [];
    private readonly GameContextTracker _tracker = new();
    private readonly Func<JournalEntry, string?> _readLine;
    private readonly Channel<Work>? _work;
    private readonly Task? _worker;
    private volatile IServiceClient[] _clientList = [];

    /// <param name="readLine">Reads an entry's JSON (tests pass their own).</param>
    /// <param name="inline">Process journal entries on the caller's thread (tests).</param>
    public ServiceHub(ServiceConfig config, IReadOnlyDictionary<ServiceId, IServiceReporter>? reporters = null,
        Func<JournalEntry, string?>? readLine = null, bool inline = false)
    {
        Config = config;
        _reporters = reporters?.ToDictionary() ?? [];
        _readLine = readLine ?? JournalFiles.ReadLine;
        foreach (var (id, reporter) in _reporters) reporter.Configured(config.State(id));
        if (!inline)
        {
            _work = Channel.CreateUnbounded<Work>(new UnboundedChannelOptions { SingleReader = true });
            _worker = Task.Run(WorkAsync);
        }
    }

    public ServiceConfig Config { get; private set; }

    /// <summary>The game state after the last journal event processed.</summary>
    public GameContext Context => _tracker.Current;

    /// <summary>The reporter for a service; a no-op one if the app gave none.</summary>
    public IServiceReporter Reporter(ServiceId id) => _reporters.TryGetValue(id, out var r) ? r : NullReporter.Instance;

    public bool HasClient(ServiceId id) => _clients.ContainsKey(id);

    /// <summary>Adds a client (one per service) and gives it the current settings.</summary>
    public void Register(IServiceClient client)
    {
        if (!_clients.TryAdd(client.Id, client))
            throw new InvalidOperationException($"A client for {client.Id} is already registered.");
        _clientList = [.. _clients.Values];
        client.Configure(Config);
    }

    /// <summary>After the user changed something in Accounts &amp; sync.</summary>
    public void Apply(ServiceConfig config)
    {
        var old = Config;
        Config = config;
        foreach (var (id, reporter) in _reporters) reporter.Configured(config.State(id));
        if (old == config) return;
        foreach (var client in _clients.Values) client.Configure(config);
    }

    /// <summary>The journal history was (re)read: rebuild the game state from it. Nothing is sent.</summary>
    public void OnHistory(IReadOnlyList<JournalEntry> entries) => Post(new History(entries));

    /// <summary>Live journal lines, from the journal service. History must not be passed here.</summary>
    public void OnLiveEntries(IReadOnlyList<JournalEntry> entries)
    {
        if (entries.Count > 0) Post(new Live(entries));
    }

    /// <summary>Checks a service's key or sign-in; says so plainly if there is no client.</summary>
    public Task<ConnectionCheck> CheckAsync(ServiceId id, CancellationToken cancellationToken = default)
    {
        if (!Config.IsReady(id)) return Task.FromResult(new ConnectionCheck(false, Config.State(id).Text));
        return _clients.TryGetValue(id, out var client)
            ? client.CheckAsync(cancellationToken)
            : Task.FromResult(new ConnectionCheck(false, "Saved. The connection itself is not built yet, so it cannot be checked."));
    }

    public async ValueTask DisposeAsync()
    {
        if (_work is not null)
        {
            _work.Writer.TryComplete();
            try { await _worker!.WaitAsync(TimeSpan.FromSeconds(2)); } catch (TimeoutException) { }
        }
        foreach (var client in _clients.Values) await client.DisposeAsync();
        _clients.Clear();
        _clientList = [];
    }

    // ---- Worker -------------------------------------------------------------------------------

    private void Post(Work work)
    {
        if (_work is null) Process(work);
        else _work.Writer.TryWrite(work);
    }

    private async Task WorkAsync()
    {
        await foreach (var work in _work!.Reader.ReadAllAsync())
        {
            try { Process(work); }
            catch (Exception ex) { Console.Error.WriteLine($"Services: {ex}"); }
        }
    }

    private void Process(Work work)
    {
        switch (work)
        {
            case History h:
                _tracker.Reset();
                // Only the last game session matters for the state: start at its Fileheader.
                var start = 0;
                for (var i = h.Entries.Count - 1; i >= 0; i--)
                    if (h.Entries[i].Event == "Fileheader") { start = i; break; }
                for (var i = start; i < h.Entries.Count; i++)
                    if (Parse(h.Entries[i]) is { } o) _tracker.Apply(h.Entries[i].Event, o);
                foreach (var client in _clientList.OfType<ICatchUpClient>()) CatchUp(client, h.Entries);
                break;

            case Live l:
                var events = new List<LiveEvent>(l.Entries.Count);
                foreach (var entry in l.Entries)
                {
                    if (Parse(entry) is not { } o) continue;
                    var context = _tracker.Apply(entry.Event, o);
                    events.Add(ToEvent(entry, o, context));
                }
                if (events.Count == 0) return;
                foreach (var client in _clientList)
                {
                    try { client.OnLiveEvents(events); }
                    catch (Exception ex) { Console.Error.WriteLine($"{client.Id}: {ex}"); }
                }
                break;
        }
    }

    /// <summary>Most events one catch-up sends (about a few weeks of play); older ones are left.</summary>
    public const int MaxCatchUp = 20_000;

    /// <summary>Replays the history after the client's mark, with the game state rebuilt from that session's start.</summary>
    private void CatchUp(ICatchUpClient client, IReadOnlyList<JournalEntry> entries)
    {
        if (client.ResumeAfter is not { } mark) return;
        var first = -1;
        for (var i = 0; i < entries.Count; i++)
            if (mark.IsBefore(entries[i].File, entries[i].Offset, entries[i].Timestamp)) { first = i; break; }
        if (first < 0) return;
        first = Math.Max(first, entries.Count - MaxCatchUp);

        var start = 0;
        for (var i = first; i >= 0; i--)
            if (entries[i].Event == "Fileheader") { start = i; break; }

        var tracker = new GameContextTracker();
        var events = new List<LiveEvent>();
        for (var i = start; i < entries.Count; i++)
        {
            if (Parse(entries[i]) is not { } o) continue;
            var context = tracker.Apply(entries[i].Event, o);
            if (i >= first) events.Add(ToEvent(entries[i], o, context));
        }
        if (events.Count == 0) return;
        try { client.OnCatchUp(events); }
        catch (Exception ex) { Console.Error.WriteLine($"Catch-up: {ex}"); }
    }

    private static LiveEvent ToEvent(JournalEntry entry, JsonObject o, GameContext context) =>
        new(entry.Event, entry.Timestamp, o, context, Path.GetDirectoryName(entry.File) ?? "",
            new JournalMark(entry.File, entry.Offset, entry.Timestamp));

    private JsonObject? Parse(JournalEntry entry)
    {
        try
        {
            return _readLine(entry) is { } line ? JsonNode.Parse(line) as JsonObject : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed class NullReporter : IServiceReporter
    {
        public static readonly NullReporter Instance = new();
        public void Configured(ServiceState state) { }
        public void Connected() { }
        public void Disconnected() { }
        public void RequestSent() { }
        public void Uploaded(int items) { }
        public void Rejected(int items, string reason) { }
        public void Queued(int count) { }
        public void DataReceived(long bytes = 0, int messages = 1) { }
        public void Failed(string message) { }
    }
}
