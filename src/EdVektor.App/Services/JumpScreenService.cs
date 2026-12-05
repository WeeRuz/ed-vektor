using System.Text.Json;
using Avalonia.Threading;
using EdVektor.App.ViewModels;
using EdVektor.Journal;
using EdVektor.Services.Contextuals;

namespace EdVektor.App.Services;

/// <summary>
/// The jump screen (System › App Contextuals › Jump screen): while you jump to another system, the system pages give
/// way to an empty screen with a bar that follows the charge and the jump, so the system you are leaving is not on show.
/// The jump is followed by <see cref="JumpTracker"/> from Status.json and the journal (StartJump, FSDJump); a timer
/// moves the bar smoothly only while a jump is under way.
/// </summary>
public sealed class JumpScreenService : ObservableObject
{
    /// <summary>The pages the jump screen covers unless set to cover every page: the system you are in.</summary>
    private static readonly PageRef[] SystemPages = [new("Exploration", "current"), new("Body")];

    private readonly SettingsStore _store;
    private readonly JournalService _journal;
    private readonly Func<PageRef> _current;
    private readonly JumpTracker _tracker = new();
    private readonly DispatcherTimer _timer;
    private bool _isShowing;
    private double _progress;
    private JumpPhase _shownPhase;

    /// <summary>Width of the bar's track in the view; <see cref="FillWidth"/> is its filled part.</summary>
    public const double BarWidth = 480;

    public JumpScreenService(SettingsStore store, JournalService journal, Func<PageRef> current)
    {
        _store = store;
        _journal = journal;
        _current = current;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => Update();
        journal.FlagsChanged += () =>
        {
            _tracker.Status(journal.Flags, DateTime.UtcNow);
            Update();
        };
        journal.LiveEntries += OnEntries;
        journal.HistoryLoaded += Learn;
    }

    private ContextualSettings Settings => _store.Current.Contextuals;

    /// <summary>The jump screen covers the open page now.</summary>
    public bool IsShowing { get => _isShowing; private set => Set(ref _isShowing, value); }

    /// <summary>0 to 1.</summary>
    public double Progress
    {
        get => _progress;
        private set
        {
            if (!Set(ref _progress, value)) return;
            OnPropertyChanged(nameof(FillWidth));
            OnPropertyChanged(nameof(PercentText));
        }
    }

    public double FillWidth => BarWidth * Progress;

    /// <summary>"CHARGING FRAME SHIFT DRIVE", "JUMPING", "ARRIVED".</summary>
    public string PhaseText => _tracker.Phase switch
    {
        JumpPhase.Charging => "CHARGING FRAME SHIFT DRIVE",
        JumpPhase.Jumping => "JUMPING TO",
        JumpPhase.Arrived => "ARRIVED IN",
        _ => "",
    };

    /// <summary>The system you are jumping to; empty while charging.</summary>
    public string SystemText => _tracker.Phase == JumpPhase.Charging ? "" : _tracker.System ?? "";
    public bool HasSystem => SystemText.Length > 0;

    /// <summary>"Class K star".</summary>
    public string StarText => _tracker.Phase == JumpPhase.Charging || string.IsNullOrEmpty(_tracker.StarClass) ? "" : $"Class {_tracker.StarClass} star";
    public bool HasStar => StarText.Length > 0;

    /// <summary>"62 %".</summary>
    public string PercentText => $"{Progress * 100:0} %";

    /// <summary>The jump screen was switched on or off, or the pages it covers changed.</summary>
    public void SettingsChanged() => Update();

    private void OnEntries(IReadOnlyList<JournalEntry> entries)
    {
        var now = DateTime.UtcNow;
        foreach (var e in entries)
        {
            switch (e.Event)
            {
                case "StartJump":
                    string? type = null, system = null, star = null;
                    if (JournalFiles.ReadLine(e) is { } line)
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(line);
                            var r = doc.RootElement;
                            type = Str(r, "JumpType");
                            system = Str(r, "StarSystem");
                            star = Str(r, "StarClass");
                        }
                        catch (JsonException) { }
                    }
                    _tracker.StartJump(type, system, star, now);
                    break;
                case "FSDJump":
                    _tracker.Arrived(now);
                    break;
                case "Shutdown" or "Died" or "LoadGame":
                    _tracker.Reset();
                    break;
            }
        }
        Update();
    }

    /// <summary>How long your jumps take, from the last 30 in the journal (StartJump to FSDJump).</summary>
    private void Learn(IReadOnlyList<JournalEntry> history)
    {
        var seconds = new List<double>();
        DateTimeOffset? arrived = null;
        for (var i = history.Count - 1; i >= 0 && seconds.Count < 30; i--)
        {
            var e = history[i];
            if (e.Event == "FSDJump") arrived = e.Timestamp;
            else if (e.Event == "StartJump" && arrived is { } a)
            {
                seconds.Add((a - e.Timestamp).TotalSeconds);
                arrived = null;
            }
            else if (e.Event is "Docked" or "Shutdown" or "LoadGame") arrived = null;
        }
        seconds.Reverse();
        _tracker.Learn(seconds);
    }

    private void Update()
    {
        var now = DateTime.UtcNow;
        var active = _tracker.Update(now);
        if (active) { if (!_timer.IsEnabled) _timer.Start(); }
        else _timer.Stop();

        var show = active && Settings.JumpScreen && (Settings.JumpScreenEverywhere || Covers(_current()));
        Progress = active ? _tracker.Progress(now) : 0;
        if (_tracker.Phase != _shownPhase)
        {
            _shownPhase = _tracker.Phase;
            OnPropertyChanged(nameof(PhaseText));
            OnPropertyChanged(nameof(SystemText));
            OnPropertyChanged(nameof(HasSystem));
            OnPropertyChanged(nameof(StarText));
            OnPropertyChanged(nameof(HasStar));
        }
        IsShowing = show;
    }

    private static bool Covers(PageRef page) => SystemPages.Any(p => p.Covers(page));

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
