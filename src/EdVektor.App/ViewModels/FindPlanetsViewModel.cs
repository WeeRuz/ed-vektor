using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Exobiology;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>The two ways to look for planets.</summary>
public enum FindMode
{
    /// <summary>Planets where a valuable species should grow and nobody seems to have claimed the first footfall bonus.</summary>
    BonusHunt,
    /// <summary>Spansh's exobiology planner: bodies where species are already on record, a sure value but no bonus.</summary>
    SureValue,
}

/// <summary>How sure a planet has to be to show it.</summary>
public enum ChanceFilter { Any, Half, Likely }

/// <summary>
/// Exobiology → Find planets. Bonus hunt: Spansh's bodies search for planets in a species' conditions with biological
/// signals, the record and EDEXO's prediction sift and rank them (<see cref="PlanetFinder"/>). Sure value: Spansh's
/// exobiology planner. Form, filters and the last answers are saved.
/// </summary>
public sealed class FindPlanetsViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const string StateFile = "exobiology-find.json";

    /// <summary>"Tour the best" takes this many systems.</summary>
    public const int TourSize = 15;

    private readonly Connections _connections;
    private readonly JournalService _journal;
    private readonly CurrentSystemService _system;
    private readonly ExplorationHistoryService? _history;
    private readonly RouteService _routes;
    private readonly Action _showRoute;
    private CancellationTokenSource? _running;
    private bool _restoring;

    private ChoiceItem<FindMode> _mode;
    private string _from = "";
    private FinderTarget _species;
    private string _radius = "500";
    private ChoiceItem<ChanceFilter> _chance;
    private bool _noRecordOnly;
    private string _maxLs = "";
    private string _maxGravity = "";

    private string _range = "";
    private bool _rangeEdited;
    private string _sureRadius = "50";
    private string _maxSystems = "25";
    private string _minValue = "5000000";
    private bool _avoidThargoids = true;
    private ShipProfile? _ship;

    private string _error = "";
    private string _progressText = "";
    private List<FinderCandidate>? _found;
    private FinderStats? _stats;
    private string _foundFor = "";
    private string _foundGenus = "";
    private ExobiologyRoute? _route;

    public FindPlanetsViewModel(Connections connections, JournalService journal, CurrentSystemService system, RouteService routes,
        Action showRoute, Action openAccounts, ExplorationHistoryService? history = null)
    {
        _connections = connections;
        _journal = journal;
        _system = system;
        _routes = routes;
        _showRoute = showRoute;
        _history = history;
        Species = PlanetFinder.Targets();
        _species = Species[0];
        _mode = Modes[0];
        _chance = Chances[0];

        FindCommand = new RelayCommand(() => _ = FindAsync());
        CancelCommand = new RelayCommand(() => _running?.Cancel());
        UseHereCommand = new RelayCommand(() => From = HereName ?? From);
        TourCommand = new RelayCommand(Tour);
        FlyCommand = new RelayCommand(Fly);
        OpenAccountsCommand = new RelayCommand(openAccounts);
        ShipRangeCommand = new RelayCommand(() =>
        {
            _rangeEdited = false;
            FillRange();
        });

        connections.Changed += () =>
        {
            OnPropertyChanged(nameof(SpanshOff));
            OnPropertyChanged(nameof(CanFind));
        };
        journal.HistoryLoaded += _ => ReadShip();
        journal.LiveEntries += entries =>
        {
            if (entries.Any(e => e.Event == "Loadout")) ReadShip();
        };
        system.Changed += () =>
        {
            if (From.Length == 0 && HereName is { } here) From = here;
            OnPropertyChanged(nameof(HereText));
        };
        _from = HereName ?? "";
        Restore();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Mode) or nameof(From) or nameof(SelectedSpecies) or nameof(Radius) or nameof(Chance)
                or nameof(NoRecordOnly) or nameof(MaxLs) or nameof(MaxGravity) or nameof(Range) or nameof(SureRadius)
                or nameof(MaxSystems) or nameof(MinValue) or nameof(AvoidThargoids))
                Save();
        };
        ReadShip();
    }

    public RelayCommand FindCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand UseHereCommand { get; }
    public RelayCommand TourCommand { get; }
    public RelayCommand FlyCommand { get; }
    public RelayCommand OpenAccountsCommand { get; }
    public RelayCommand ShipRangeCommand { get; }

    // ---- The question ----

    public IReadOnlyList<ChoiceItem<FindMode>> Modes { get; } =
    [
        new(FindMode.BonusHunt, "Bonus hunt",
            "Planets where the species should grow and nobody who shares data has mapped or sampled it: the first footfall bonus (×5) is likely still there. A strong lead, not a promise."),
        new(FindMode.SureValue, "Sure value",
            "Spansh's exobiology planner: bodies where commanders have already logged valuable species. You know what is there, but the first footfall bonus is gone."),
    ];

    public ChoiceItem<FindMode> Mode
    {
        get => _mode;
        set
        {
            if (!Set(ref _mode, value ?? Modes[0])) return;
            OnPropertyChanged(nameof(IsBonusHunt));
            OnPropertyChanged(nameof(IsSureValue));
            OnPropertyChanged(nameof(FindText));
            OnPropertyChanged(nameof(HasShip));
        }
    }

    public bool IsBonusHunt => Mode.Value == FindMode.BonusHunt;
    public bool IsSureValue => Mode.Value == FindMode.SureValue;
    public string FindText => IsBonusHunt ? "Find planets" : "Plan route";

    public string From { get => _from; set => Set(ref _from, value ?? ""); }
    private string? HereName => _system.Current?.Name ?? _routes.SystemName;
    public string HereText => HereName is { } s ? "You are in " + s : "";

    /// <summary>Species worth 10 M cr or more, most valuable first.</summary>
    public IReadOnlyList<FinderTarget> Species { get; }

    public FinderTarget SelectedSpecies { get => _species; set => Set(ref _species, value ?? Species[0]); }

    public string Radius { get => _radius; set => Set(ref _radius, value ?? ""); }

    public IReadOnlyList<ChoiceItem<ChanceFilter>> Chances { get; } =
    [
        new(ChanceFilter.Any, "Any chance", ""),
        new(ChanceFilter.Half, "50 % or more", ""),
        new(ChanceFilter.Likely, "80 % or more", ""),
    ];

    public ChoiceItem<ChanceFilter> Chance
    {
        get => _chance;
        set
        {
            if (Set(ref _chance, value ?? Chances[0])) Refilter();
        }
    }

    public bool NoRecordOnly
    {
        get => _noRecordOnly;
        set
        {
            if (Set(ref _noRecordOnly, value)) Refilter();
        }
    }

    /// <summary>Leave out planets further than this from the arrival star (empty: any).</summary>
    public string MaxLs
    {
        get => _maxLs;
        set
        {
            if (Set(ref _maxLs, value ?? "")) Refilter();
        }
    }

    /// <summary>Leave out planets heavier than this, in g (empty: any).</summary>
    public string MaxGravity
    {
        get => _maxGravity;
        set
        {
            if (Set(ref _maxGravity, value ?? "")) Refilter();
        }
    }

    // Sure value
    public string Range
    {
        get => _range;
        set
        {
            if (Set(ref _range, value ?? "") && !_restoring) _rangeEdited = true;
        }
    }

    public string SureRadius { get => _sureRadius; set => Set(ref _sureRadius, value ?? ""); }
    public string MaxSystems { get => _maxSystems; set => Set(ref _maxSystems, value ?? ""); }
    public string MinValue { get => _minValue; set => Set(ref _minValue, value ?? ""); }
    public bool AvoidThargoids { get => _avoidThargoids; set => Set(ref _avoidThargoids, value); }

    public string ShipText => _ship is null ? "" : $"{CurrentShip.Name(_ship)} · FSD {_ship.Fsd.Label}";
    public bool HasShip => _ship is not null && IsSureValue;
    public bool SpanshOff => !_connections.Config.SpanshLookups;

    // ---- Running ----

    public bool IsRunning => _running is not null;
    public bool CanFind => !IsRunning && !SpanshOff;
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public string Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error.Length > 0;

    private async Task FindAsync()
    {
        if (IsRunning) return;
        if (string.IsNullOrWhiteSpace(From))
        {
            Error = "Fill in where to search from.";
            return;
        }
        Error = "";
        _running = new CancellationTokenSource();
        RaiseRunning();
        try
        {
            if (IsBonusHunt) await HuntAsync(_running.Token);
            else await PlanAsync(_running.Token);
        }
        catch (OperationCanceledException)
        {
            Error = "Stopped.";
        }
        catch (PlotException ex)
        {
            Error = ex.Message;
        }
        finally
        {
            _running.Dispose();
            _running = null;
            ProgressText = "";
            RaiseRunning();
        }
    }

    private async Task HuntAsync(CancellationToken cancel)
    {
        if (ParseDouble(Radius) is not (> 0 and var radius))
        {
            Error = "Fill in the radius in light years.";
            return;
        }
        radius = Math.Min(radius, 5000);
        var from = From.Trim();
        // Measured from where you are when that is the start; otherwise Spansh looks the system up.
        var here = _system.Current is { Position: { } p } s && string.Equals(s.Name, from, StringComparison.OrdinalIgnoreCase) ? p : ((double, double, double)?)null;
        var query = new FinderQuery(SelectedSpecies.Id, here, radius, ReferenceSystem: from);
        var footfalled = Footfalled();
        var progress = new Progress<string>(t => ProgressText = t);
        ProgressText = "Asking Spansh for planets…";
        var finder = new PlanetFinder(_connections.Plotter);
        var (found, stats) = await Task.Run(() => finder.FindAsync(query, n => footfalled.Contains(n), progress, cancel), cancel);
        _found = found;
        _stats = stats;
        _foundGenus = SelectedSpecies.Genus;
        _foundFor = $"{SelectedSpecies.Name} within {radius.ToString("#,0", Inv)} ly of {from}";
        Refilter();
        Save();
    }

    /// <summary>Bodies your own journal says someone has landed on (the Scan's WasFootfalled).</summary>
    private HashSet<string> Footfalled()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_history is not { IsReady: true }) return names;
        foreach (var s in _history.Systems)
            foreach (var b in s.Bodies.Values)
                if (b.WasFootfalled == true) names.Add(b.Name);
        return names;
    }

    private async Task PlanAsync(CancellationToken cancel)
    {
        if (ParseDouble(Range) is not (> 0 and var range))
        {
            Error = "Fill in the jump range in light years.";
            return;
        }
        var request = new ExobiologyRequest(From, range, Math.Max(1, ParseInt(SureRadius) ?? 50), Math.Max(1, ParseInt(MaxSystems) ?? 25),
            Math.Max(0, ParseLong(MinValue) ?? 5_000_000), AvoidThargoids: AvoidThargoids);
        var progress = new Progress<TimeSpan>(waited => ProgressText = $"Spansh is looking… {waited.TotalSeconds:0} s");
        ProgressText = "Sending the question to Spansh…";
        var route = await Task.Run(() => _connections.Plotter.PlotAsync(request, progress, cancel), cancel);
        _route = route;
        FillRouteRows();
        Save();
    }

    private void RaiseRunning()
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(CanFind));
    }

    // ---- Bonus hunt answer ----

    public ObservableCollection<FindPlanetRow> Planets { get; } = [];
    public bool HasPlanets => _found is not null;
    public bool HasNoPlanets => _found is not null && Planets.Count == 0;
    public string PlanetsTitle => _foundFor;

    public string PlanetsSummary => _stats is not { } s || _found is null ? "" :
        $"{Planets.Count} of {_found.Count} planets shown · {s.Examined:#,0} examined of {s.Matched:#,0} in range" +
        (s.Examined < s.Matched ? $" (nearest first, out to {s.ReachLy:#,0} ly)" : "");

    public string LeftOutText
    {
        get
        {
            if (_stats is not { } s) return "";
            var parts = new List<string>();
            if (s.Sampled > 0) parts.Add($"{s.Sampled} sampled already");
            if (s.MappedWithout > 0) parts.Add($"{s.MappedWithout} mapped without {SpeciesGenus()}");
            if (s.RuledOut > 0) parts.Add($"{s.RuledOut} where it cannot grow");
            if (s.Populated > 0) parts.Add($"{s.Populated} in populated systems");
            if (s.Footfalled > 0) parts.Add($"{s.Footfalled} you know someone landed on");
            return parts.Count == 0 ? "" : "Left out: " + string.Join(" · ", parts);
        }
    }

    public bool HasLeftOut => LeftOutText.Length > 0;

    private string SpeciesGenus() => _foundGenus.Length > 0 ? _foundGenus : "it";

    private IEnumerable<FinderCandidate> Shown()
    {
        if (_found is null) yield break;
        var min = Chance.Value switch { ChanceFilter.Half => 0.5, ChanceFilter.Likely => 0.8, _ => 0 };
        var maxLs = ParseDouble(MaxLs);
        var maxG = ParseDouble(MaxGravity);
        foreach (var c in _found)
        {
            if (c.Chance < min) continue;
            if (NoRecordOnly && c.Evidence != FinderEvidence.NoRecord) continue;
            if (maxLs is > 0 && c.DistanceLs > maxLs) continue;
            if (maxG is > 0 && c.GravityG > maxG) continue;
            yield return c;
        }
    }

    private void Refilter()
    {
        Planets.Clear();
        var i = 0;
        foreach (var c in Shown()) Planets.Add(new FindPlanetRow(c, ++i));
        foreach (var n in new[] { nameof(HasPlanets), nameof(HasNoPlanets), nameof(PlanetsTitle), nameof(PlanetsSummary), nameof(LeftOutText), nameof(HasLeftOut), nameof(CanTour), nameof(TourText) })
            OnPropertyChanged(n);
        if (!_restoring) Save();
    }

    public bool CanTour => Planets.Count > 0;
    public string TourText => $"Tour the best {Math.Min(TourSize, TourSystems().Count)}";

    /// <summary>The systems of the best planets shown, nearest neighbour first from where you are.</summary>
    private List<RouteStop> TourSystems()
    {
        var best = Planets.Select(r => r.Candidate)
            .GroupBy(c => c.System, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(TourSize)
            .Select(c => new RouteStop(c.System, c.SystemId64, null, c.Position))
            .ToList();
        var at = _system.Current?.Position;
        var tour = new List<RouteStop>();
        while (best.Count > 0)
        {
            var next = at is { } p
                ? best.OrderBy(s => s.Position is { } q ? Dist(p, q) : double.MaxValue).First()
                : best[0];
            tour.Add(next);
            best.Remove(next);
            at = next.Position ?? at;
        }
        return tour;
    }

    private static double Dist((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));

    private void Tour()
    {
        var stops = TourSystems();
        if (stops.Count == 0) return;
        _routes.Feed(new PlannedRoute("Bonus hunt: " + _foundFor, stops, DateTimeOffset.Now, false));
        _showRoute();
    }

    // ---- Sure value answer ----

    /// <summary>A system row, then a row for each body with its species.</summary>
    public ObservableCollection<object> RouteRows { get; } = [];
    public bool HasRoute => _route is not null;
    public string RouteTitle => _route is not { Systems.Count: > 0 } r ? "" : $"{r.Systems[0].Name}  →  {r.Systems[^1].Name}";
    public string RouteSummary => _route is not { } r ? "" :
        $"{r.Systems.Count} systems · {r.Bodies} bodies · about {r.Jumps} jumps · ≈ {RichesViewModel.Credits(r.Value)}";
    public string WebUrl => _route?.WebUrl ?? "";

    private void FillRouteRows()
    {
        RouteRows.Clear();
        if (_route is { } route)
            for (var i = 0; i < route.Systems.Count; i++)
            {
                var s = route.Systems[i];
                RouteRows.Add(new SureSystemRow(s, i));
                foreach (var b in s.Bodies.OrderBy(b => b.Distance)) RouteRows.Add(new SureBodyRow(b, s.Name));
            }
        foreach (var n in new[] { nameof(HasRoute), nameof(RouteTitle), nameof(RouteSummary), nameof(WebUrl) })
            OnPropertyChanged(n);
    }

    private void Fly()
    {
        if (_route is not { } r) return;
        var stops = r.Systems.Select(s => new RouteStop(s.Name, s.Id64, null, s.Position)).ToList();
        _routes.Feed(new PlannedRoute("Spansh exobiology", stops, DateTimeOffset.Now, false));
        _showRoute();
    }

    // ---- Ship ----

    private void ReadShip()
    {
        _ship = CurrentShip.Read(_journal, _connections, out _);
        FillRange();
        OnPropertyChanged(nameof(HasShip));
        OnPropertyChanged(nameof(ShipText));
    }

    private void FillRange()
    {
        if (_rangeEdited || _ship is not { } ship) return;
        _range = ship.JumpRange(ship.TankSize, 0).ToString("0.00", Inv);
        OnPropertyChanged(nameof(Range));
    }

    // ---- Saved ----

    public sealed record State(FindMode Mode, string From, string SpeciesId, string Radius, ChanceFilter Chance, bool NoRecordOnly,
        string MaxLs, string MaxGravity, string Range, bool RangeEdited, string SureRadius, string MaxSystems, string MinValue,
        bool AvoidThargoids, List<FinderCandidate>? Found, FinderStats? Stats, string? FoundFor, string? FoundGenus, ExobiologyRoute? Route);

    private void Save()
    {
        if (_restoring) return;
        SavedState.Save(StateFile, new State(Mode.Value, From, SelectedSpecies.Id, Radius, Chance.Value, NoRecordOnly, MaxLs, MaxGravity,
            Range, _rangeEdited, SureRadius, MaxSystems, MinValue, AvoidThargoids, _found, _stats, _foundFor, _foundGenus, _route));
    }

    private void Restore()
    {
        if (SavedState.Load<State>(StateFile) is not { } s) return;
        _restoring = true;
        _mode = Modes.FirstOrDefault(m => m.Value == s.Mode) ?? Modes[0];
        _from = s.From ?? _from;
        _species = Species.FirstOrDefault(t => t.Id == s.SpeciesId) ?? Species[0];
        _radius = s.Radius ?? "500";
        _chance = Chances.FirstOrDefault(c => c.Value == s.Chance) ?? Chances[0];
        _noRecordOnly = s.NoRecordOnly;
        _maxLs = s.MaxLs ?? "";
        _maxGravity = s.MaxGravity ?? "";
        _range = s.Range ?? "";
        _rangeEdited = s.RangeEdited;
        _sureRadius = s.SureRadius ?? "50";
        _maxSystems = s.MaxSystems ?? "25";
        _minValue = s.MinValue ?? "5000000";
        _avoidThargoids = s.AvoidThargoids;
        if (s.Found is not null)
        {
            _found = s.Found;
            _stats = s.Stats;
            _foundFor = s.FoundFor ?? "";
            _foundGenus = s.FoundGenus ?? "";
            Refilter();
        }
        if (s.Route is { Systems.Count: > 0 } route)
        {
            _route = route;
            FillRouteRows();
        }
        _restoring = false;
    }

    private static int? ParseInt(string s) => ParseLong(s) is { } v and >= int.MinValue and <= int.MaxValue ? (int)v : null;

    private static long? ParseLong(string s) =>
        long.TryParse(s.Trim().Replace(" ", "").Replace(",", ""), NumberStyles.Integer, Inv, out var v) ? v : null;

    private static double? ParseDouble(string s) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var v) ? v : null;
}

/// <summary>A planet found on a bonus hunt.</summary>
public sealed class FindPlanetRow(FinderCandidate c, int rank)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public FinderCandidate Candidate => c;
    public string RankText => rank.ToString(Inv);
    public string System => c.System;

    /// <summary>"B 3" rather than the whole name.</summary>
    public string BodyText => c.Body.StartsWith(c.System, StringComparison.OrdinalIgnoreCase) && c.Body.Length > c.System.Length
        ? c.Body[c.System.Length..].Trim() : c.Body;
    public string FullName => c.Body;
    public string DistanceText => c.DistanceLy.ToString("#,0", Inv) + " ly";
    public string ArrivalText => c.DistanceLs is { } ls ? ls.ToString("#,0", Inv) + " ls" : "";
    public string ConditionsText => string.Join(" · ", new[]
    {
        c.Atmosphere,
        c.TemperatureK is { } t ? t.ToString("0", Inv) + " K" : null,
        c.GravityG is { } g ? g.ToString("0.00", Inv) + " g" : null,
        c.BioSignals > 0 ? $"{c.BioSignals} bio" : null,
    }.Where(s => !string.IsNullOrEmpty(s)));
    public double Chance => c.Chance;
    public double BarWidth => Math.Clamp(c.Chance, 0, 1) * 60;
    public string ChanceText => (c.Chance * 100).ToString("0", Inv) + " %";
    public bool IsNoRecord => c.Evidence == FinderEvidence.NoRecord;
    public bool IsMapped => c.Evidence == FinderEvidence.Mapped;
    public string EvidenceTip => IsNoRecord
        ? "Nobody who shares data has mapped or sampled this planet."
        : "Mapped with the DSS: the genus is there, but nobody has logged samples. Someone may still have landed.";
    public string ValueText => "≈ " + RichesViewModel.Credits((long)(c.Chance * c.FirstLoggedValue));
    public string ValueTip => $"{RichesViewModel.Credits(c.FirstLoggedValue)} with the first footfall bonus, times the chance" +
        (c.LastData is { } d ? $". Spansh last heard of the planet {d:yyyy-MM-dd}." : ".");
}

/// <summary>A system on Spansh's exobiology route.</summary>
public sealed class SureSystemRow(ExobiologySystem system, int index)
{
    public string NumberText => index == 0 ? "◦" : index.ToString(CultureInfo.InvariantCulture);
    public string Name => system.Name;
    public string JumpsText => index == 0 || system.Jumps == 0 ? "" : system.Jumps == 1 ? "1 jump" : $"{system.Jumps} jumps";
    public string BodiesText => system.Bodies.Count switch { 0 => "", 1 => "1 body", var n => $"{n} bodies" };
    public string ValueText => system.Value > 0 ? "≈ " + RichesViewModel.Credits(system.Value) : "";
}

/// <summary>A body with species on record.</summary>
public sealed class SureBodyRow(ExobiologyBody body, string systemName)
{
    public string Name => body.Name.StartsWith(systemName, StringComparison.OrdinalIgnoreCase) && body.Name.Length > systemName.Length
        ? body.Name[systemName.Length..].Trim() : body.Name;
    public string FullName => body.Name;
    public string SpeciesText => string.Join(", ", body.Species.Select(s => s.Species));
    public string DistanceText => body.Distance.ToString("#,0", CultureInfo.InvariantCulture) + " ls";
    public string ValueText => RichesViewModel.Credits(body.Value);
}
