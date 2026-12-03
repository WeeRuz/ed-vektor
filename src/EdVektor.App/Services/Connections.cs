using System.Net;
using EdVektor.Services;
using EdVektor.Services.Boxels;
using EdVektor.Services.Eddn;
using EdVektor.Services.Gec;
using EdVektor.Services.Inara;
using EdVektor.Services.Market;
using EdVektor.Services.Edsm;
using EdVektor.Services.Spansh;
using EdVektor.Services.Systems;

namespace EdVektor.App.Services;

/// <summary>
/// Connections at run time: the saved choices, the <see cref="ServiceHub"/> that hands them to the
/// service clients, and the status bar channels that show them. Lives on the UI thread.
/// </summary>
public sealed class Connections : IAsyncDisposable
{
    private readonly SettingsStore _store;
    private readonly ApiActivity _api;
    private readonly JournalService _journal;

    public Connections(SettingsStore store, JournalService journal, ApiActivity api)
    {
        _store = store;
        _api = api;
        _journal = journal;
        Software = SoftwareIdentity.Create(AppVersion());
        Hub = new ServiceHub(ServiceConfig.From(Accounts, Software), api.Reporters);
        api.Eddn.SetPaused(Accounts.Eddn.Paused);
        api.Eddn.PauseChanged += paused => Update(a => a.Eddn.Paused = paused);
        // The history only sets the game state (where you are, which game); only live lines are sent on.
        journal.HistoryLoaded += Hub.OnHistory;
        journal.LiveEntries += Hub.OnLiveEntries;

        _http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        });
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(Software.UserAgent);
        var state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EDVektor");
        Hub.Register(new EdsmClient(_http, api.Edsm, stateFile: Path.Combine(state, "edsm-sync.json")));
        Hub.Register(new InaraClient(_http, api.Inara, stateFile: Path.Combine(state, "inara-sync.json")));
        var eddn = new EddnClient(_http, api.Eddn, stateFile: Path.Combine(state, "eddn-queue.json"));
        // Every commander's markets from the live feed go into the price book, which is kept on disk.
        eddn.FeedMessage += (schema, message) => Feed.Count(schema, Prices.OnFeed(schema, message));
        _eddn = eddn;
        Hub.Register(eddn);
        _pricesFile = Path.Combine(state, "prices.bin");
        PricesLoaded = Task.Run(() => Prices.Load(_pricesFile));
        _pricesSaver = new Timer(_ => SavePrices(), null, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2));
        Lookup = new SystemLookup(_http, api.Edsm, api.Spansh, cacheFile: Path.Combine(state, "system-lookups.json"));
        Lookup.Configure(Hub.Config);
        Plotter = new SpanshPlotter(_http, api.Spansh);
        Boxels = new BoxelLookup(Plotter, _http, api.Edsm);
        BoxelFinder = new BoxelFinder(Boxels);
        Gec = new GecCatalog(_http, Path.Combine(state, "gec-pois.json"));
        Stations = new SpanshStations(Plotter, Prices);
        // Clients first, so EDSM can catch up on what it missed when the history arrives.
        if (journal.Entries.Count > 0) Hub.OnHistory([.. journal.Entries]);
    }

    private readonly HttpClient _http;
    private readonly EddnClient _eddn;
    private readonly string _pricesFile;
    private readonly Timer _pricesSaver;
    private int _saving;

    /// <summary>Every market seen: your own, the EDDN feed and Spansh's answers (Economy › Market).</summary>
    public PriceBook Prices { get; } = new();

    /// <summary>The live feed's messages this run (System › Market data).</summary>
    public FeedCounter Feed { get; } = new();

    /// <summary>Connected to the EDDN relay right now.</summary>
    public bool FeedConnected => _eddn.Listener?.IsConnected == true;

    /// <summary>The price book on disk, and when it was last written.</summary>
    public FileInfo PricesFile => new(_pricesFile);

    /// <summary>Writes the price book now if anything changed (off the UI thread).</summary>
    public Task SavePricesNowAsync() => Task.Run(SavePrices);

    /// <summary>Done when the saved prices have been read (in the background).</summary>
    public Task PricesLoaded { get; }

    /// <summary>Spansh's stations search, feeding <see cref="Prices"/>.</summary>
    public SpanshStations Stations { get; }

    /// <summary>Writes the price book when something changed (off the UI thread; the timer calls it every two minutes).</summary>
    private void SavePrices()
    {
        if (!PricesLoaded.IsCompleted || !Prices.IsDirty || Interlocked.Exchange(ref _saving, 1) == 1) return;
        try { Prices.Save(_pricesFile); }
        finally { Volatile.Write(ref _saving, 0); }
    }

    public SoftwareIdentity Software { get; }

    /// <summary>The status bar's channels: what each service has done this session.</summary>
    public ApiActivity Api => _api;
    public ServiceHub Hub { get; }

    /// <summary>EDSM and Spansh lookups of systems (the Navigation page's route).</summary>
    public SystemLookup Lookup { get; }

    /// <summary>Spansh's galaxy plotter.</summary>
    public SpanshPlotter Plotter { get; }

    /// <summary>Spansh and EDSM lookups of boxels (Scanners › Boxel).</summary>
    public BoxelLookup Boxels { get; }

    /// <summary>EDAstro's Galactic Exploration Catalog (Scanners › Galaxy map), cached for a week.</summary>
    public GecCatalog Gec { get; }

    /// <summary>The one boxel finder: only one search runs at a time.</summary>
    public BoxelFinder BoxelFinder { get; }

    /// <summary>The saved choices. Change them with <see cref="Update"/>.</summary>
    public AccountSettings Accounts => _store.Current.Accounts;

    /// <summary>The choices with the keys opened, as the clients get them.</summary>
    public ServiceConfig Config => Hub.Config;

    /// <summary>The commander in the journal, to suggest as the EDSM name.</summary>
    public string? JournalCommander => _journal.Commander.Commander;

    /// <summary>Raised after every change (the Accounts page refreshes from it).</summary>
    public event Action? Changed;

    /// <summary>Changes the settings, saves them and passes them on to the clients and the status bar.</summary>
    public void Update(Action<AccountSettings> change)
    {
        change(Accounts);
        _store.Save();
        Hub.Apply(ServiceConfig.From(Accounts, Software));
        Lookup.Configure(Hub.Config);
        _api.Eddn.SetPaused(Accounts.Eddn.Paused);
        Perf.Raise(Changed, "Connections");
    }

    public async ValueTask DisposeAsync()
    {
        _journal.HistoryLoaded -= Hub.OnHistory;
        _journal.LiveEntries -= Hub.OnLiveEntries;
        await Hub.DisposeAsync();
        await Lookup.DisposeAsync();
        await _pricesSaver.DisposeAsync();
        await Task.Run(SavePrices);
        _http.Dispose();
    }

    private static string? AppVersion() =>
        System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;
}
