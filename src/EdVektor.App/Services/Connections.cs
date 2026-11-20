using EdVektor.Services;

namespace EdVektor.App.Services;

/// <summary>
/// Accounts &amp; sync at run time: the saved choices, the <see cref="ServiceHub"/> that hands them to the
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
        // Only live lines go to the services; the history read at start-up never does.
        journal.LiveEntries += Hub.OnLiveEntries;
    }

    public SoftwareIdentity Software { get; }
    public ServiceHub Hub { get; }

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
        _api.Eddn.SetPaused(Accounts.Eddn.Paused);
        Changed?.Invoke();
    }

    public ValueTask DisposeAsync()
    {
        _journal.LiveEntries -= Hub.OnLiveEntries;
        return Hub.DisposeAsync();
    }

    private static string? AppVersion() =>
        System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;
}
