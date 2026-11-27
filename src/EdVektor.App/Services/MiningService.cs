using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Services.Alerts;

namespace EdVektor.App.Services;

/// <summary>
/// Economy › Mining: mining sessions, ring hotspots and Rhino surface mining, from the whole journal (read in the
/// background) and followed live. Deposits (positions from Status.json, live only), your notes on mining locations
/// and your prospector targets are saved between runs. New lines give the mining alerts (System › Alerts). Lives on
/// the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class MiningService
{
    public const string DepositsFile = "mining-deposits.json";
    public const string NotesFile = "mining-notes.json";
    public const string TargetsFile = "mining-targets.json";

    private readonly JournalService _journal;
    private readonly AlertService? _alerts;
    private readonly Dictionary<string, string> _notes;
    private List<ProspectTarget> _targets;
    private int _generation;
    private int _savedDeposits;

    public MiningService(JournalService journal, AlertService? alerts = null)
    {
        _journal = journal;
        _alerts = alerts;
        _notes = new(SavedState.Load<Dictionary<string, string>>(NotesFile) ?? [], StringComparer.Ordinal);
        _targets = [.. (SavedState.Load<List<ProspectTarget>>(TargetsFile) ?? DefaultTargets).Where(t => t.Symbol is { Length: > 0 })];
        Tracker.Targets = _targets;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        journal.SurfaceChanged += () => Perf.Raise(Moved, "Mining Moved");
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>Targets until you set your own: the commodities miners go for, at shares worth stopping for.</summary>
    public static readonly IReadOnlyList<ProspectTarget> DefaultTargets =
    [
        new("platinum", 25), new("painite", 25), new("osmium", 25), new("palladium", 30), new("gold", 30),
    ];

    /// <summary>What the journal has said so far. Replaced when the history is read again.</summary>
    public MiningTracker Tracker { get; private set; } = new();

    public bool IsReady { get; private set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action? Changed;

    /// <summary>You moved or turned on a body (Status.json): the surface radar follows.</summary>
    public event Action? Moved;

    /// <summary>Where you are on a body, live (Status.json).</summary>
    public SurfacePosition? Here => _journal.Surface;

    public IReadOnlyList<ProspectTarget> Targets => _targets;

    public void SetTargets(IEnumerable<ProspectTarget> targets)
    {
        _targets = [.. targets.Where(t => t.Symbol is { Length: > 0 })];
        Tracker.Targets = _targets;
        SavedState.Save(TargetsFile, _targets);
    }

    public static string NoteKey(SiteKey k) => $"{k.SystemAddress}/{k.BodyId}/{k.Location?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}";

    public string Note(SiteKey k) => _notes.GetValueOrDefault(NoteKey(k)) ?? "";

    /// <summary>Your note on a mining location; an empty one is removed.</summary>
    public void SetNote(SiteKey k, string text)
    {
        var key = NoteKey(k);
        if (string.IsNullOrWhiteSpace(text)) { if (!_notes.Remove(key)) return; }
        else if (_notes.GetValueOrDefault(key) == text) return;
        else _notes[key] = text;
        SavedState.Save(NotesFile, _notes);
    }

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "Mining");
        var targets = _targets;
        Task.Run(() =>
        {
            var tracker = new MiningTracker { Targets = targets };
            tracker.RestoreDeposits(SavedState.Load<List<Deposit>>(DepositsFile));
            JournalReplay.History(entries, MiningTracker.Events, (n, t, e) => tracker.Observe(n, t, e));
            tracker.TakeNotices(); // old news
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                tracker.Targets = _targets;
                Tracker = tracker;
                _savedDeposits = tracker.DepositsRevision;
                IsReady = true;
                Perf.Raise(Changed, "Mining");
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (!JournalReplay.Live(entries, MiningTracker.Events, (n, t, e) => Tracker.Observe(n, t, e, _journal.Surface))) return;
        if (Tracker.DepositsRevision != _savedDeposits)
        {
            _savedDeposits = Tracker.DepositsRevision;
            SavedState.Save(DepositsFile, Tracker.Deposits.ToList());
        }
        if (_alerts is not null)
            foreach (var a in MiningAlerts.From(Tracker.TakeNotices(), _alerts.Settings.Wants, DateTimeOffset.Now)) _alerts.Fire(a);
        else Tracker.TakeNotices();
        Perf.Raise(Changed, "Mining");
    }
}
