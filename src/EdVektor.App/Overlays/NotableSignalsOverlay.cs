using Avalonia;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the Notable signals overlay shows: the signals in space of the system you are in whose group is notable
/// (Settings › Notable signals): phenomena, tourist beacons, megaships, installations, USS… Its own overlay, so it can
/// sit apart from Notable bodies. Phenomena first, then by group; those that run out show the time left.
/// Layout: Overlays/Layouts/notable-signals.axaml.
/// </summary>
public sealed class NotableSignalsOverlay : ObservableObject
{
    public const string Key = "notable-signals";

    /// <summary>Rows the overlay shows at most; the rest are counted in the heading.</summary>
    public const int MaxRows = 8;

    public static readonly OverlayDefinition Definition = new(Key, "Notable signals",
        "The signals in space worth knowing about (Settings › Notable signals): phenomena, tourist beacons, megaships, USS…",
        "notable-signals.axaml", new Point(0.03, 0.50), IconKey: "Icon.Signal",
        DefaultModes: [GameMode.Space, GameMode.Supercruise, GameMode.SystemMap, GameMode.Fss],
        IsEmpty: d => ((NotableSignalsOverlay)d).HasNoSignals, HidesWhenEmpty: true);

    private readonly CurrentSystemService _system;
    private readonly NotableSignalsOption _notable;
    private readonly DispatcherTimer _clock;

    public NotableSignalsOverlay(CurrentSystemService system, NotableSignalsOption notable)
    {
        _system = system;
        _notable = notable;
        // Time left counts down; signals that run out leave the list.
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => Rebuild()) { IsEnabled = false };
        system.Changed += Rebuild;
        notable.Changed += Rebuild;
        Rebuild();
    }

    public IReadOnlyList<SignalRow> Signals { get; private set; } = [];
    public bool HasSignals => Signals.Count > 0;
    public bool HasNoSignals => Signals.Count == 0;

    public string EmptyText => !_system.IsReady ? "Reading the journal…"
        : _system.Current is null ? "No system yet"
        : "No notable signals here";

    /// <summary>"3", or "8 OF 12" when there are more than fit.</summary>
    public string CountText { get; private set; } = "";

    private void Rebuild()
    {
        var sys = _system.IsReady ? _system.Current : null;
        var all = sys is null ? [] : Lines(sys, DateTimeOffset.UtcNow, _notable);
        Signals = [.. all.Take(MaxRows)];
        CountText = all.Count == 0 ? "" : all.Count > MaxRows ? $"{MaxRows} OF {all.Count}" : $"{all.Count}";
        _clock.IsEnabled = all.Any(r => r.SecondsLeft is not null);
        foreach (var n in new[] { nameof(Signals), nameof(HasSignals), nameof(HasNoSignals), nameof(EmptyText), nameof(CountText) })
            OnPropertyChanged(n);
    }

    /// <summary>The notable signals of <paramref name="sys"/> still there: by group (phenomena first), then by name.</summary>
    internal static IReadOnlyList<SignalRow> Lines(SystemScan sys, DateTimeOffset now, NotableSignalsOption notable) =>
    [
        .. SignalsViewModel.Rows(sys, now, notable)
            .Where(r => r.IsNotable)
            .OrderBy(r => r.Category)
            .ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase),
    ];
}
