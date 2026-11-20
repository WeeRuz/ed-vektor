using EdVektor.Journal;

namespace EdVektor.Services;

/// <summary>
/// Holds the service clients and feeds them: settings when they change, live journal lines as they come.
/// A service without a client still gets its state reported, so the status bar can say it is on but not
/// built yet.
/// </summary>
public sealed class ServiceHub : IAsyncDisposable
{
    private readonly Dictionary<ServiceId, IServiceReporter> _reporters;
    private readonly Dictionary<ServiceId, IServiceClient> _clients = [];

    public ServiceHub(ServiceConfig config, IReadOnlyDictionary<ServiceId, IServiceReporter>? reporters = null)
    {
        Config = config;
        _reporters = reporters?.ToDictionary() ?? [];
        foreach (var (id, reporter) in _reporters) reporter.Configured(config.State(id));
    }

    public ServiceConfig Config { get; private set; }

    /// <summary>The reporter for a service; a no-op one if the app gave none.</summary>
    public IServiceReporter Reporter(ServiceId id) => _reporters.TryGetValue(id, out var r) ? r : NullReporter.Instance;

    public bool HasClient(ServiceId id) => _clients.ContainsKey(id);

    /// <summary>Adds a client (one per service) and gives it the current settings.</summary>
    public void Register(IServiceClient client)
    {
        if (!_clients.TryAdd(client.Id, client))
            throw new InvalidOperationException($"A client for {client.Id} is already registered.");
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

    /// <summary>Live journal lines, from the journal service. History must not be passed here.</summary>
    public void OnLiveEntries(IReadOnlyList<JournalEntry> entries)
    {
        if (entries.Count == 0) return;
        foreach (var client in _clients.Values) client.OnLiveEntries(entries);
    }

    /// <summary>Checks a service's key or sign-in; says so plainly if there is no client yet.</summary>
    public Task<ConnectionCheck> CheckAsync(ServiceId id, CancellationToken cancellationToken = default)
    {
        if (!Config.IsReady(id)) return Task.FromResult(new ConnectionCheck(false, Config.State(id).Text));
        return _clients.TryGetValue(id, out var client)
            ? client.CheckAsync(cancellationToken)
            : Task.FromResult(new ConnectionCheck(false, "Saved. The connection itself is not built yet, so it cannot be checked."));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients.Values) await client.DisposeAsync();
        _clients.Clear();
    }

    private sealed class NullReporter : IServiceReporter
    {
        public static readonly NullReporter Instance = new();
        public void Configured(ServiceState state) { }
        public void Connected() { }
        public void Disconnected() { }
        public void RequestSent() { }
        public void DataReceived(long bytes = 0, int messages = 1) { }
        public void Failed(string message) { }
    }
}
