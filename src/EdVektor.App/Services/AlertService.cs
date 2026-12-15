using System.Collections.ObjectModel;
using Avalonia.Threading;
using EdVektor.App.Overlays;
using EdVektor.App.ViewModels;
using EdVektor.Services.Alerts;
using EdVektor.Voice;

namespace EdVektor.App.Services;

/// <summary>An alert in the log on System › Alerts (and in alerts-log.json, so the log is there after a restart).</summary>
public sealed record LoggedAlert(string Kind, string Group, string Title, string Text, AlertTone Tone, string? Value, DateTimeOffset Time)
{
    [System.Text.Json.Serialization.JsonIgnore] public string TimeText => Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    [System.Text.Json.Serialization.JsonIgnore] public string GroupText => Group.ToUpperInvariant();
    [System.Text.Json.Serialization.JsonIgnore] public bool HasText => Text.Length > 0;
    [System.Text.Json.Serialization.JsonIgnore] public string ValueText => Value ?? "";
    [System.Text.Json.Serialization.JsonIgnore] public bool IsGold => Tone == AlertTone.Gold;
    [System.Text.Json.Serialization.JsonIgnore] public bool IsGood => Tone == AlertTone.Good;
    [System.Text.Json.Serialization.JsonIgnore] public bool IsWarn => Tone == AlertTone.Warn;
    [System.Text.Json.Serialization.JsonIgnore] public bool IsBad => Tone == AlertTone.Bad;
}

/// <summary>
/// Gives alerts: shows the toast, speaks the line and logs it, as the kind's switches on System › Alerts say. Anything
/// in the app that has something to tell hands an <see cref="Alert"/> to <see cref="Fire"/>: the watchers of the
/// current system and the route (<see cref="AlertWatcher"/>), and later Market › Deals &amp; alerts. Whoever wants to
/// know about every alert listens to <see cref="Fired"/>. Lives on the UI thread.
/// </summary>
public sealed class AlertService : ObservableObject
{
    public const string LogFile = "alerts-log.json";
    public const int LogSize = 40;

    /// <summary>At most this many lines wait to be spoken; more are left unsaid (the toasts still show).</summary>
    private const int MaxWaiting = 3;

    private readonly SettingsStore _store;
    private readonly VoiceService _voice;
    private readonly Dictionary<string, DateTimeOffset> _recent = [];
    private readonly object _gate = new();
    private Task _speaking = Task.CompletedTask;
    private int _waiting;

    public AlertService(SettingsStore store, VoiceService voice)
    {
        _store = store;
        _voice = voice;
        Settings = store.Current.Alerts;
        Toasts = new ToastOverlay(Settings);
        foreach (var a in SavedState.Load<List<LoggedAlert>>(LogFile) ?? []) Log.Add(a);
    }

    public AlertSettings Settings { get; }

    /// <summary>The toast overlay's data (its window is one of the overlays).</summary>
    public ToastOverlay Toasts { get; }

    /// <summary>The toast overlay in the overlay engine; set once the engine is made.</summary>
    public OverlayEntry? ToastEntry
    {
        get => _toastEntry;
        set
        {
            _toastEntry = value;
            if (value is null) return;
            // Moved against another edge: toasts come in from there now.
            value.EdgeChanged += edge =>
            {
                if (Settings.Edge == edge) return;
                Settings.Edge = edge;
                Toasts.SettingsChanged();
                _store.Save();
                OnPropertyChanged(nameof(Edge));
            };
        }
    }

    private OverlayEntry? _toastEntry;

    /// <summary>The screen edge the toast strip is against.</summary>
    public EdVektor.Services.Ui.ScreenEdge Edge => Settings.Edge;

    /// <summary>
    /// The strip is being moved (or not any more): while it is, it holds example toasts, so you see where they will
    /// be; they go when you are done.
    /// </summary>
    public void Moving(bool moving)
    {
        if (moving == _moving) return;
        _moving = moving;
        if (moving)
        {
            var now = DateTimeOffset.Now;
            Toasts.ShowStill(new[] { AlertKind.NotScoopable, AlertKind.BioSignals, AlertKind.ValuableBody }
                .TakeLast(Settings.MaxShown).Select(k => Sample(k, now)));
        }
        else Toasts.Clear();
    }

    private bool _moving;

    /// <summary>Alerts given, newest first (at most <see cref="LogSize"/>).</summary>
    public ObservableCollection<LoggedAlert> Log { get; } = [];

    /// <summary>An alert was given (after its switches: it showed, spoke or both). On the UI thread.</summary>
    public event Action<Alert>? Fired;

    public bool VoiceOn => _voice.Settings.Enabled;

    /// <summary>
    /// Gives <paramref name="alert"/> if its kind is on: toast, voice, log, <see cref="Fired"/>. The same alert again
    /// within <see cref="Alert.Repeat"/> is left out. Returns whether it was given. Any thread.
    /// </summary>
    public bool Fire(Alert alert)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Fire(alert));
            return true;
        }
        if (!Settings.Wants(alert.Kind)) return false;
        var key = alert.Kind.Key + "|" + alert.Title + "|" + alert.Text;
        if (_recent.TryGetValue(key, out var last) && alert.Time - last < Alert.Repeat && alert.Time >= last) return false;
        _recent[key] = alert.Time;
        if (_recent.Count > 200) _recent.Clear();

        var s = Settings.For(alert.Kind);
        if (s.Toast) Toasts.Show(alert);
        if (s.Voice) Say(alert.Speech);
        AddToLog(alert);
        Fired?.Invoke(alert);
        return true;
    }

    /// <summary>Shows and speaks an example of <paramref name="kind"/>, whatever its switches (the Test buttons).</summary>
    public void Test(AlertKind kind)
    {
        var alert = Sample(kind, DateTimeOffset.Now);
        Toasts.Show(alert);
        // From the app the game is not in front: show the strip anyway while the example is up.
        ToastEntry?.ForceShow(TimeSpan.FromSeconds(Settings.Seconds) + ToastOverlay.FadeTime);
        Say(alert.Speech, force: true);
    }

    /// <summary>Shows and speaks <paramref name="alert"/> as a try, whatever its switches (an own alert's Test).</summary>
    public void Test(Alert alert)
    {
        Toasts.Show(alert);
        ToastEntry?.ForceShow(TimeSpan.FromSeconds(Settings.Seconds) + ToastOverlay.FadeTime);
        Say(alert.Speech, force: true);
    }

    /// <summary>The own alerts changed (made, changed, removed): saved, and the page lists them anew.</summary>
    public void CustomChanged()
    {
        _store.Save();
        Perf.Raise(CustomListChanged, "Alert CustomListChanged");
    }

    /// <summary>An own alert was made, changed or removed.</summary>
    public event Action? CustomListChanged;

    /// <summary>Takes away the toasts and the line being spoken.</summary>
    public void Hush()
    {
        Toasts.Clear();
        _voice.Stop();
    }

    public void ClearLog()
    {
        Log.Clear();
        SavedState.Save<List<LoggedAlert>>(LogFile, null);
    }

    /// <summary>The settings changed: saved, and the strip takes its new size.</summary>
    public void SettingsChanged()
    {
        Toasts.SettingsChanged();
        _store.Save();
        ToastEntry?.Window?.InvalidateMeasure();
    }

    private void AddToLog(Alert a)
    {
        Log.Insert(0, new LoggedAlert(a.Kind.Key, a.Kind.Group, a.Title, a.Text, a.Tone, a.Value, a.Time));
        while (Log.Count > LogSize) Log.RemoveAt(Log.Count - 1);
        SavedState.Save(LogFile, Log.ToList());
    }

    /// <summary>
    /// Speaks a line in the alerts' queue (one after another, never over each other), if the voice is on; for others
    /// that tell things, like the accolade toasts.
    /// </summary>
    public void Speak(string text, bool force = false) => Say(text, force);

    /// <summary>Lines are spoken one after another, not over each other.</summary>
    private void Say(string text, bool force = false)
    {
        if (text.Length == 0 || (!force && !_voice.Settings.Enabled)) return;
        lock (_gate)
        {
            if (_waiting >= MaxWaiting) return;
            _waiting++;
            _speaking = _speaking.ContinueWith(async _ =>
            {
                try { await _voice.SpeakAsync(text).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { Console.Error.WriteLine("Alert voice: " + ex.Message); }
                finally { lock (_gate) _waiting--; }
            }, TaskScheduler.Default).Unwrap();
        }
    }

    /// <summary>An example of each kind, for the Test buttons and the preview.</summary>
    public static Alert Sample(AlertKind kind, DateTimeOffset now) => kind.Key switch
    {
        "valuable_body" => new(kind, "Earth-like world · A 3", "First discovery · not mapped by anyone",
            "Earth-like world, A 3. Worth about 2.4 million when mapped.", AlertTone.Gold, "2.4M CR", now),
        "bio_signals" => new(kind, "3 bio signals · A 2 a", "High metal content world · no footfall yet",
            "3 biological signals on A 2 a. Likely worth 4 million.", AlertTone.Good, "≈4M CR", now),
        "species_analysed" => new(kind, "Stratum Tectonicas analysed", "A 2 a · first footfall ×5",
            "Stratum Tectonicas analysed. Worth 97 million with first footfall.", AlertTone.Good, "97M CR", now),
        "all_bodies" => new(kind, "All 14 bodies found", "Synuefe AB-C d1-2", "All 14 bodies found. The system is worth about 12 million.",
            AlertTone.Info, "12M CR", now),
        "not_scoopable" => new(kind, "Next star can't be scooped", "T Tauri star · Synuefe AB-C d1-3",
            "Next star is not scoopable. T Tauri star.", AlertTone.Warn, null, now),
        "special_star" => new(kind, "Neutron star next", "Synuefe AB-C d1-4", "Neutron star next. Not scoopable.", AlertTone.Warn, null, now),
        "refuel_here" => new(kind, "Refuel stop · scoop here", "Synuefe AB-C d1-5 · K class star",
            "Refuel stop. Scoop the star here.", AlertTone.Warn, null, now),
        "spansh_more_bodies" => new(kind, "Spansh knows more bodies · Synuefe AB-C d1-5", "Spansh 3 bodies, EDSM 1 · consider scanning the system",
            "Spansh knows 3 bodies here, EDSM only 1. Consider scanning the system.", AlertTone.Warn, "+2", now),
        "spansh_lacks_bodies" => new(kind, "EDSM knows more bodies than Spansh · Synuefe AB-C d1-5", "EDSM 4 bodies, Spansh none yet · consider scanning the system",
            "EDSM knows 4 bodies here, Spansh none. Consider scanning the system.", AlertTone.Warn, "+4", now),
        "mission_done" => new(kind, "Mission complete · Deliver 20 units of Gold", "Jameson Memorial · Shinrarta Dezhra · Pilots' Federation",
            "Mission complete. Hand it in at Jameson Memorial.", AlertTone.Good, "1.2M CR", now),
        "massacre_done" => new(kind, "Massacre stack complete · Pirates of Synuefe", "6 missions · 4 factions to hand in to",
            "Massacre stack complete. All 60 kills against Pirates of Synuefe done.", AlertTone.Gold, "48M CR", now),
        "mission_expiring" => new(kind, "Expires in 45 minutes · Deliver 20 units of Gold", "Jameson Memorial · Shinrarta Dezhra",
            "Mission expires in 45 minutes. Deliver 20 units of Gold.", AlertTone.Warn, null, now),
        "mining_motherlode" => new(kind, "Motherlode · Void Opals", "Material content: High · 2 A Ring",
            "Motherlode. Void Opals. Crack it.", AlertTone.Gold, null, now),
        "mining_prospect" => new(kind, "Good asteroid · Platinum 32%", "Material content: High · 2 A Ring",
            "Good asteroid. Platinum, 32 percent.", AlertTone.Good, null, now),
        "mining_hold_full" => new(kind, "Cargo hold full", "256 of 256 t · 2 A Ring", "Cargo hold full. 256 tonnes.", AlertTone.Warn, null, now),
        "illegal_cargo" => new(kind, "Illegal cargo · Lave", "Narcotics 12 t. Sell it on the black market or keep away from scans.",
            "Warning. Narcotics is illegal in Lave.", AlertTone.Bad, "12 t", now),
        _ => new(kind, kind.Title, "", kind.Title + ".", AlertTone.Info, null, now),
    };
}
