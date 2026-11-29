using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Services.Contextuals;

namespace EdVektor.App.Services;

/// <summary>
/// System › App Contextuals: opens the page you chose for each view of the game (the FSS, docked, the galaxy map...)
/// when the game moves to it. Where you are comes from the same place as the HUD overlays' contextual settings
/// (<see cref="JournalService.Mode"/>); when to switch is <see cref="PageSwitcher"/>: at once on the change, unless you are using the app. Nothing switches before
/// <see cref="Start"/> (the app opens on the page you left it on), and a timer runs only while a switch waits for you to stop using the app.
/// </summary>
public sealed class AppContextualsService
{
    private readonly SettingsStore _store;
    private readonly JournalService _journal;
    private readonly Func<PageRef> _current;
    private readonly Action<PageRef> _open;
    private readonly Func<bool> _usingApp;
    private readonly DispatcherTimer _timer;
    private bool _started;

    public AppContextualsService(SettingsStore store, JournalService journal, Func<PageRef> current, Action<PageRef> open, Func<bool> usingApp)
    {
        _store = store;
        _journal = journal;
        _current = current;
        _open = open;
        _usingApp = usingApp;
        Switcher = new PageSwitcher(Settings);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => Tick();
        journal.ModeChanged += OnModeChanged;
    }

    public ContextualSettings Settings => _store.Current.Contextuals;
    public PageSwitcher Switcher { get; }

    /// <summary>Where you are in the game; null when not known.</summary>
    public GameMode? Mode => _journal.Mode;

    /// <summary>The last page opened by itself, for the page: "FSS → Exploration › Current system".</summary>
    public PageSwitch? LastSwitch { get; private set; }
    public DateTime? LastSwitchAt { get; private set; }

    /// <summary>The view changed or a page was opened by itself. UI thread.</summary>
    public event Action? Changed;

    /// <summary>From now on views switch pages (after the loading cover is gone).</summary>
    public void Start() => _started = true;

    public void Save() => _store.Save();

    /// <summary>Lock view: no page opens by itself until unlocked (the lock at the right of the section menu).</summary>
    public bool Locked
    {
        get => Settings.Locked;
        set
        {
            if (Settings.Locked == value) return;
            Settings.Locked = value;
            SettingsChanged();
            Perf.Raise(Changed, "Contextuals Changed");
        }
    }

    /// <summary>A setting changed: a waiting switch follows the new settings, and off or locked drops it.</summary>
    public void SettingsChanged()
    {
        if (!Settings.SwitchPages || Settings.Locked)
        {
            Switcher.Cancel();
            Switcher.Forget();
            _timer.Stop();
        }
        Save();
    }

    private void OnModeChanged()
    {
        if (_started)
        {
            Switcher.OnMode(_journal.Mode, _current(), DateTime.UtcNow);
            // Try at once: a view without a wait (a map or scanner) switches in this very frame, like the overlays.
            Tick();
            if (Switcher.IsPending) _timer.Start(); else _timer.Stop();
        }
        Perf.Raise(Changed, "Contextuals Changed");
    }

    private void Tick()
    {
        var go = Switcher.Tick(_current(), DateTime.UtcNow, _usingApp());
        if (!Switcher.IsPending) _timer.Stop();
        if (go is null) return;
        using (Perf.Activity("Contextual switch to " + go.To.Section)) _open(go.To);
        LastSwitch = go;
        LastSwitchAt = DateTime.Now;
        Perf.Raise(Changed, "Contextuals Changed");
    }
}
