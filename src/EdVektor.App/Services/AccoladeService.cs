using Avalonia.Threading;
using EdVektor.App.Overlays;
using EdVektor.App.ViewModels;
using EdVektor.Journal;
using EdVektor.Services.Accolades;
using EdVektor.Voice;

namespace EdVektor.App.Services;

/// <summary>
/// Accolades: the rewards for finding or achieving something new. Today that is Accolades › Personal Records
/// (<see cref="PersonalRecords"/>, from the whole journal); later Accolades pages add their own trackers here and hand
/// what they earn to <see cref="Tell"/>. The history is read in the background (nothing from it is celebrated); new
/// journal lines are followed live, and what they earn comes up as an accolade toast (its own gold strip), with a
/// chime and the voice, as System › Alerts › Accolades says. Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class AccoladeService : ObservableObject
{
    /// <summary>When you last looked at the accolades (what came after is "new"), saved between runs.</summary>
    private const string StateFile = "accolades.json";

    private readonly SettingsStore _store;
    private readonly AlertService _alerts;
    private readonly Lazy<IAudioOut> _audio = new(AudioOut.Create);
    private int _generation;
    private OverlayEntry? _entry;
    private bool _moving;

    public AccoladeService(JournalService journal, SettingsStore store, AlertService alerts)
    {
        _store = store;
        _alerts = alerts;
        Settings = store.Current.Accolades;
        Toasts = new AccoladeToastOverlay(Settings);
        Toasts.Showing += OnShowing;
        SeenUntil = SavedState.Load<Saved>(StateFile)?.SeenUntil;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    private sealed record Saved(DateTimeOffset? SeenUntil);

    public AccoladeSettings Settings { get; }

    /// <summary>The accolade toasts' data (its window is one of the overlays).</summary>
    public AccoladeToastOverlay Toasts { get; }

    /// <summary>Personal records, finds, feats, totals and milestones. Replaced when the history is read again.</summary>
    public PersonalRecords Records { get; private set; } = new();

    private readonly List<IAccoladeSource> _sources = [];

    /// <summary>Another page that earns accolades (Vektor Missions...): its points join the score, its accolades the timeline.</summary>
    public void AddSource(IAccoladeSource source)
    {
        _sources.Add(source);
        source.Changed += () => Perf.Raise(Changed, "Accolade");
    }

    /// <summary>The whole accolade score: Personal Records and every other source.</summary>
    public long Score => Records.Score + _sources.Sum(s => s.Points);

    public int Level => AccoladePoints.Level(Score);

    /// <summary>How many accolades in all.</summary>
    public int EarnedCount => Records.Earned + _sources.Sum(s => s.Count);

    /// <summary>Accolades earned from every source, oldest first (the newest <see cref="PersonalRecords.TimelineSize"/>).</summary>
    public IReadOnlyList<Accolade> Timeline => _sources.Count == 0
        ? [.. Records.Timeline]
        : [.. Records.Timeline.Concat(_sources.SelectMany(s => s.Earned)).OrderBy(a => a.Time).TakeLast(PersonalRecords.TimelineSize)];

    public bool IsReady { get; private set; }

    /// <summary>Accolades earned after this were not seen on the page yet.</summary>
    public DateTimeOffset? SeenUntil { get; private set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action? Changed;

    /// <summary>An accolade was earned while playing (on the UI thread), whether or not it gave a toast.</summary>
    public event Action<Accolade>? Earned;

    /// <summary>The accolade toast strip in the overlay engine; set once the engine is made.</summary>
    public OverlayEntry? Entry
    {
        get => _entry;
        set
        {
            _entry = value;
            if (value is null) return;
            value.ShowAlways = () => Settings.ShowWithoutGame;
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

    public EdVektor.Services.Ui.ScreenEdge Edge => Settings.Edge;

    /// <summary>The page was looked at: everything earned so far counts as seen.</summary>
    public void MarkSeen()
    {
        var newest = Timeline.LastOrDefault()?.Time;
        if (newest is null || SeenUntil >= newest) return;
        SeenUntil = newest;
        SavedState.Save(StateFile, new Saved(SeenUntil));
        Perf.Raise(Changed, "Accolade");
    }

    /// <summary>Tells an accolade earned now: toast, chime and voice, as the settings say.</summary>
    public void Tell(Accolade a)
    {
        Earned?.Invoke(a);
        if (!Settings.Wants(a.Kind)) return;
        // The sound and the voice come when the toast comes up (it can wait for room).
        Toasts.Show(a);
    }

    /// <summary>Shows an example of <paramref name="kind"/> over the game, with its sound and voice, whatever the switches.</summary>
    public void Test(AccoladeKind kind)
    {
        _testing = true;
        try { Toasts.Show(AccoladeToastOverlay.Sample(kind, DateTimeOffset.Now)); }
        finally { _testing = false; }
        Entry?.ForceShow(TimeSpan.FromSeconds(Settings.Seconds) + AccoladeToastOverlay.FadeTime);
    }

    private bool _testing;

    /// <summary>The strip is being moved (or not any more): it holds example toasts while it is.</summary>
    public void Moving(bool moving)
    {
        if (moving == _moving) return;
        _moving = moving;
        if (moving)
        {
            var now = DateTimeOffset.Now;
            Toasts.ShowStill(new[] { AccoladeKind.Mission, AccoladeKind.Milestone, AccoladeKind.Find, AccoladeKind.Record }
                .TakeLast(Settings.MaxShown).Select(k => AccoladeToastOverlay.Sample(k, now)));
        }
        else Toasts.Clear();
    }

    /// <summary>The settings changed: saved, and the strip takes its new size.</summary>
    public void SettingsChanged()
    {
        Toasts.SettingsChanged();
        _store.Save();
        Entry?.Window?.InvalidateMeasure();
    }

    /// <summary>Plays the sound a kind of accolade gets (the Test button too).</summary>
    public void PlaySound(Accolade a)
    {
        var big = a.Kind == AccoladeKind.Find || a.Kind is AccoladeKind.Milestone or AccoladeKind.Mission && a.Tier >= 3;
        var wav = RewardSound.Wav(big ? RewardSound.Kind.Fanfare : RewardSound.Kind.Chime, Settings.Volume);
        _ = Task.Run(async () =>
        {
            try { await _audio.Value.PlayAsync(wav, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Console.Error.WriteLine("Accolade sound: " + ex.Message); }
        });
    }

    private void OnShowing(Accolade a)
    {
        if (Settings.Sound || _testing) PlaySound(a);
        if (Settings.Voice || _testing) _alerts.Speak(a.Speech, force: _testing);
    }

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "Accolade");
        Task.Run(() =>
        {
            var records = new PersonalRecords();
            JournalReplay.History(entries, PersonalRecords.Events, records.Observe);
            records.TakeNews(); // old news
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Records = records;
                IsReady = true;
                // First start: what the journal already holds counts as seen, so only new accolades show as new.
                if (SeenUntil is null) MarkSeen();
                Perf.Raise(Changed, "Accolade");
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (!JournalReplay.Live(entries, PersonalRecords.Events, Records.Observe)) return;
        foreach (var a in Records.TakeNews()) Tell(a);
        Perf.Raise(Changed, "Accolade");
    }
}
