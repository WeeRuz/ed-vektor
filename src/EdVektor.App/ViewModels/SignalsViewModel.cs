using System.Collections.ObjectModel;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Exploration › Signals: the signals in space of the system you are in (stations, carriers, megaships, USS, tourist
/// beacons, phenomena…), never the signals on planets. Filtered by group (or the notable ones) and sorted by any column;
/// both are saved. Signals whose time has run out are left out.
/// </summary>
public sealed class SignalsViewModel : ObservableObject
{
    private const string StateFile = "exploration-signals.json";

    /// <summary>The filter that shows every signal.</summary>
    public const string AllFilter = "all";

    /// <summary>The filter that shows the notable groups (Settings › Notable signals).</summary>
    public const string NotableFilter = "notable";

    private readonly CurrentSystemService _system;
    private readonly NotableSignalsOption _notable;
    private readonly DispatcherTimer _clock;
    private string _filter;

    public SignalsViewModel(CurrentSystemService system, NotableSignalsOption notable)
    {
        _system = system;
        _notable = notable;
        _filter = SavedState.Load<Saved>(StateFile)?.Filter ?? AllFilter;
        Filters =
        [
            new(AllFilter, "All", this),
            new(NotableFilter, "Notable", this),
            .. SignalCategories.All.Select(c => new SignalFilterChoice(c.ToString(), SignalCategories.Plural(c), this)),
        ];
        Sort = new ColumnSort<SignalRow>("exploration-signals", Rebuild,
            new("Signal", r => r.Title),
            new("Type", r => (int)r.Category),
            new("Details", r => r.DetailsText.Length == 0 ? null : r.DetailsText),
            new("Left", r => r.SecondsLeft)).Start("Type", descending: false);
        // Time left counts down; signals that run out leave the list.
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => Rebuild()) { IsEnabled = false };
        system.Changed += Rebuild;
        notable.Changed += Rebuild;
        Rebuild();
    }

    private sealed record Saved(string Filter);

    public ObservableCollection<SignalRow> Signals { get; } = [];

    /// <summary>The column the list is sorted by (click a heading); by group until one is chosen.</summary>
    public ColumnSort<SignalRow> Sort { get; }

    /// <summary>Every filter; the groups without signals are hidden (<see cref="SignalFilterChoice.IsShown"/>).</summary>
    public IReadOnlyList<SignalFilterChoice> Filters { get; }

    public string Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value)) return;
            SavedState.Save(StateFile, new Saved(value));
            Rebuild();
        }
    }

    public bool IsLoading => !_system.IsReady;
    public bool HasSignals => Signals.Count > 0;
    public bool HasNone => _system.IsReady && Signals.Count == 0;
    public string SummaryText { get; private set; } = "";
    public string NoneText { get; private set; } = "";

    private void Rebuild()
    {
        var sys = _system.IsReady ? _system.Current : null;
        var now = DateTimeOffset.UtcNow;
        var all = sys is null ? [] : Rows(sys, now, _notable);
        foreach (var f in Filters) f.Count = all.Count(r => Keeps(f.Key, r));
        Signals.Clear();
        foreach (var r in Sort.Apply(all.Where(r => Keeps(Filter, r)))) Signals.Add(r);
        SummaryText = sys is null ? "" : $"{sys.Name} · {all.Count} {(all.Count == 1 ? "signal" : "signals")} in space";
        NoneText = sys is null ? "No system yet."
            : all.Count == 0 ? "No signals found here yet. Honk and open the FSS: the stations, carriers, signal sources and phenomena it finds show up here."
            : "No signals of this kind here.";
        _clock.IsEnabled = all.Any(r => r.SecondsLeft is not null);
        foreach (var f in Filters) f.Refresh();
        OnPropertyChanged(string.Empty);
    }

    private bool Keeps(string filter, SignalRow row) => filter switch
    {
        AllFilter => true,
        NotableFilter => row.IsNotable,
        _ => row.Category.ToString() == filter,
    };

    /// <summary>The signals of <paramref name="sys"/> still there at <paramref name="now"/>, in the order they were found.</summary>
    internal static List<SignalRow> Rows(SystemScan sys, DateTimeOffset now, NotableSignalsOption notable) =>
        [.. sys.Signals.Where(s => !s.IsExpired(now)).Select(s => new SignalRow(s, now, notable.IsNotable(s.Category)))];
}

/// <summary>A filter button on Exploration › Signals.</summary>
public sealed class SignalFilterChoice(string key, string label, SignalsViewModel owner) : ObservableObject
{
    public string Key { get; } = key;
    public int Count { get; set; }
    public string Label => $"{label} {Count:#,0}";
    public bool IsActive => owner.Filter == Key;

    /// <summary>All and Notable always; a group only when it has signals (or it is the one chosen).</summary>
    public bool IsShown => Key is SignalsViewModel.AllFilter or SignalsViewModel.NotableFilter || Count > 0 || IsActive;

    public RelayCommand SelectCommand { get; } = new(() => owner.Filter = key);

    public void Refresh()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsShown));
    }
}

/// <summary>One signal in space, for the Signals tab and the Notable signals overlay.</summary>
public sealed class SignalRow
{
    public SignalRow(SystemSignal signal, DateTimeOffset now, bool notable)
    {
        Signal = signal;
        IsNotable = notable;
        SecondsLeft = signal.ExpiresAt is { } end ? Math.Max(0, (end - now).TotalSeconds) : null;
    }

    public SystemSignal Signal { get; }
    public SignalCategory Category => Signal.Category;

    /// <summary>Its group counts as notable (Settings › Notable signals).</summary>
    public bool IsNotable { get; }

    /// <summary>Seconds until it goes away; null for signals that stay.</summary>
    public double? SecondsLeft { get; }

    /// <summary>
    /// What to call it: the kind of USS ("Encoded emissions") or phenomenon ("Life cloud"), whose names say nothing
    /// ("Unidentified signal source"), else its name ("Hamilton Gateway").
    /// </summary>
    public string Title => Category is SignalCategory.Uss or SignalCategory.Phenomenon && Signal.Detail is { } d ? d : Signal.Name;

    /// <summary>"USS", "Megaship", "Tourist beacon"…</summary>
    public string TypeText => SignalCategories.Name(Category);

    /// <summary>"Threat 2 · The Azure Dragons · Boom" for a USS, "Coriolis starport" for a station…</summary>
    public string DetailsText
    {
        get
        {
            var s = Signal;
            if (Category == SignalCategory.Uss)
            {
                var parts = new List<string>();
                if (s.ThreatLevel is { } threat) parts.Add($"Threat {threat}");
                if (s.Faction is { } faction) parts.Add(faction);
                if (s.State is { } state) parts.Add(state);
                return string.Join(" · ", parts);
            }
            return Kind(s.Type) ?? "";
        }
    }

    /// <summary>"USS · Threat 2 · The Azure Dragons": the type, and the details when there are any (the overlay).</summary>
    public string SubText => DetailsText is { Length: > 0 } d ? $"{TypeText} · {d}" : TypeText;

    /// <summary>"24 min", "1 h 05", or empty for signals that stay.</summary>
    public string LeftText => SecondsLeft switch
    {
        null => "",
        < 60 => "< 1 min",
        < 3600 and var t => $"{(int)(t / 60)} min",
        var t => $"{(int)(t / 3600)} h {(int)(t % 3600 / 60):00}",
    };

    /// <summary>Under ten minutes left.</summary>
    public bool IsEnding => SecondsLeft < 600;

    /// <summary>The kind of station or carrier, from the game's signal type.</summary>
    private static string? Kind(string type) => type switch
    {
        "StationCoriolis" => "Coriolis starport",
        "StationONeilOrbis" => "Orbis starport",
        "StationBernalSphere" => "Ocellus starport",
        "StationONeilCylinder" => "Cylinder starport",
        "StationDodec" => "Dodec starport",
        "StationMegaShip" => "Megaship you can dock at",
        "AsteroidBase" or "StationAsteroid" => "Asteroid base",
        "Outpost" => "Outpost",
        "FleetCarrier" => "Fleet carrier",
        "SquadronCarrier" => "Squadron carrier",
        "Titan" => "Titan",
        _ => null,
    };
}
