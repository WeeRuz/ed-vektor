using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Gec;

namespace EdVektor.App.ViewModels;

/// <summary>How the path and the systems are coloured.</summary>
public enum MapColoring { Age, Data }

/// <summary>Which part of your travels the map shows.</summary>
public enum MapPeriod { All, SinceSale, Month, Week, Day }

/// <summary>A system you pinned on the map.</summary>
public sealed record MapPin(string Name, long? Address, double X, double Y, double Z, DateTimeOffset Added);

/// <summary>The galaxy map as you left it (galaxy-map.json).</summary>
public sealed class GalaxyMapState
{
    public bool HasCamera { get; set; }
    public double CenterX { get; set; }
    public double CenterZ { get; set; }
    public double Scale { get; set; }
    public bool ShowPath { get; set; } = true;
    public bool ShowSystems { get; set; } = true;
    public bool ShowRoute { get; set; } = true;
    public bool ShowLandmarks { get; set; } = true;
    public bool ShowPins { get; set; } = true;
    public bool SectorGrid { get; set; }
    public bool ShowRegions { get; set; } = true;
    public bool ShowGec { get; set; } = true;
    /// <summary>GEC categories switched off.</summary>
    public List<string> HiddenGecTypes { get; set; } = [];
    public double GalaxyBrightness { get; set; } = 0.8;
    public MapColoring Coloring { get; set; } = MapColoring.Age;
    public MapPeriod Period { get; set; } = MapPeriod.All;
    public MapTarget? Selected { get; set; }
    public List<MapPin> Pins { get; set; } = [];
}

/// <summary>One button of a segmented choice.</summary>
public sealed class MapChoice(object value, string label, string tip, Action select) : ObservableObject
{
    private bool _isActive;
    public object Value { get; } = value;
    public string Label { get; } = label;
    public string Tip { get; } = tip;
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
    public RelayCommand SelectCommand { get; } = new(select);
}

/// <summary>A colour in the legend.</summary>
public sealed record LegendItem(IBrush Brush, string Label);

/// <summary>A GEC category that can be shown or hidden.</summary>
public sealed class GecTypeToggle(string type, int count, bool shown, Action<GecTypeToggle> changed) : ObservableObject
{
    private bool _isShown = shown;
    public string Type { get; } = type;
    public int Count { get; } = count;
    public string Label => $"{Type} ({Count})";
    public bool IsShown
    {
        get => _isShown;
        set
        {
            if (Set(ref _isShown, value)) changed(this);
        }
    }
}

/// <summary>A search hit.</summary>
public sealed record MapSearchHit(MapTarget Target, string Kind);

/// <summary>
/// Scanners › Galaxy map: the whole galaxy, your path through it from the journal, the current route, landmarks and
/// your own pins, with filters. Everything you set (where you look, the layers, pins) is kept between runs.
/// </summary>
public sealed class GalaxyMapViewModel : ObservableObject
{
    public const string StateFile = "galaxy-map.json";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly TravelService _travel;
    private readonly ExplorationHistoryService _history;
    private readonly RouteService _routes;
    private readonly GecCatalog? _gec;
    private GecState _gecState = GecState.Empty;
    private GalaxyRegions? _regions;
    private bool _gecLoading;
    private readonly GalaxyMapState _state;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _rebuildTimer;
    private GalaxyScene _scene = GalaxyScene.Empty;
    private bool _framedOnce;
    private string _search = "";

    // Age: old to new. Data: nothing scanned, unsold, sold, lost. Then the gap colour.
    private static readonly Color[] AgeColors =
    [
        Color.Parse("#3A2E5C7A"), Color.Parse("#5C3A7590"), Color.Parse("#803F93AE"),
        Color.Parse("#A63FB3CC"), Color.Parse("#D03DD9EB"), Color.Parse("#FF8BEAF4"),
    ];
    private static readonly Color[] DataColors =
    [
        Color.Parse("#9055687A"), Color.Parse("#FFE8C25A"), Color.Parse("#D05BE39A"), Color.Parse("#E0FF5A6A"),
    ];
    private static readonly Color GapColor = Color.Parse("#5055687A");

    public GalaxyMapViewModel(TravelService travel, ExplorationHistoryService history, RouteService routes, GecCatalog? gec = null)
    {
        _gec = gec;
        _travel = travel;
        _history = history;
        _routes = routes;
        _state = SavedState.Load<GalaxyMapState>(StateFile) ?? new GalaxyMapState();
        _state.Pins ??= [];
        _state.HiddenGecTypes ??= [];

        Camera = new GalaxyCamera();
        if (_state.HasCamera && _state.Scale > 0)
        {
            Camera.Set(_state.CenterX, _state.CenterZ, _state.Scale);
            _framedOnce = true;
        }
        // (The constructor that takes a callback would start them at once.)
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _saveTimer.Tick += (_, _) => SaveNow();
        _rebuildTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _rebuildTimer.Tick += (_, _) =>
        {
            _rebuildTimer.Stop();
            Rebuild();
        };
        Camera.Moved += () =>
        {
            _state.HasCamera = true;
            (_state.CenterX, _state.CenterZ, _state.Scale) = (Camera.CenterX, Camera.CenterZ, Camera.Scale);
            Save();
        };

        Colorings =
        [
            new(MapColoring.Age, "Age", "Your first jumps faint, the latest bright", () => SetColoring(MapColoring.Age)),
            new(MapColoring.Data, "Data", "By what became of the scans: unsold, sold or lost", () => SetColoring(MapColoring.Data)),
        ];
        Periods =
        [
            new(MapPeriod.All, "All", "Everything in your journal", () => SetPeriod(MapPeriod.All)),
            new(MapPeriod.SinceSale, "Since sale", "Since you last sold exploration data", () => SetPeriod(MapPeriod.SinceSale)),
            new(MapPeriod.Month, "30 days", "The last 30 days", () => SetPeriod(MapPeriod.Month)),
            new(MapPeriod.Week, "7 days", "The last 7 days", () => SetPeriod(MapPeriod.Week)),
            new(MapPeriod.Day, "24 h", "The last 24 hours", () => SetPeriod(MapPeriod.Day)),
        ];
        Mark();

        CenterOnYouCommand = new RelayCommand(CenterOnYou);
        FrameTravelsCommand = new RelayCommand(FrameTravels);
        FrameRouteCommand = new RelayCommand(FrameRoute);
        // The bright disc, a little inside its faint edge.
        const double disc = 39000;
        WholeGalaxyCommand = new RelayCommand(() => Camera.Frame(
            Galaxy.CoreX - disc, Galaxy.CoreZ - disc, Galaxy.CoreX + disc, Galaxy.CoreZ + disc));
        TogglePinCommand = new RelayCommand(TogglePin);
        FlyToSelectedCommand = new RelayCommand(() => { if (Selected is { } s) Camera.FlyTo(s.X, s.Z, Math.Max(Camera.Scale, 0.5)); });
        ClearSelectionCommand = new RelayCommand(() => Select(null));

        // A change made in the last second before closing is kept too.
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Exit += (_, _) => { if (_saveTimer.IsEnabled) SaveNow(); };

        RefreshGecCommand = new RelayCommand(() => _ = LoadGec(force: true));
        GalaxyRegions.Get().ContinueWith(t =>
        {
            _regions = t.Result;
            Rebuild();
        }, TaskScheduler.FromCurrentSynchronizationContext());
        _ = LoadGec(force: false);

        travel.Changed += SoonRebuild;
        history.Changed += SoonRebuild;
        routes.Changed += SoonRebuild;
        Rebuild();
    }

    public GalaxyCamera Camera { get; }

    public GalaxyScene Scene { get => _scene; private set => Set(ref _scene, value); }

    public IReadOnlyList<MapChoice> Colorings { get; }
    public IReadOnlyList<MapChoice> Periods { get; }

    public RelayCommand CenterOnYouCommand { get; }
    public RelayCommand FrameTravelsCommand { get; }
    public RelayCommand FrameRouteCommand { get; }
    public RelayCommand WholeGalaxyCommand { get; }
    public RelayCommand TogglePinCommand { get; }
    public RelayCommand FlyToSelectedCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public RelayCommand RefreshGecCommand { get; }

    // ---- Layers ------------------------------------------------------------------------------------------------

    public bool ShowPath { get => _state.ShowPath; set => Toggle(v => _state.ShowPath = v, _state.ShowPath, value); }
    public bool ShowSystems { get => _state.ShowSystems; set => Toggle(v => _state.ShowSystems = v, _state.ShowSystems, value); }
    public bool ShowRoute { get => _state.ShowRoute; set => Toggle(v => _state.ShowRoute = v, _state.ShowRoute, value); }
    public bool ShowLandmarks { get => _state.ShowLandmarks; set => Toggle(v => _state.ShowLandmarks = v, _state.ShowLandmarks, value); }
    public bool ShowPins { get => _state.ShowPins; set => Toggle(v => _state.ShowPins = v, _state.ShowPins, value); }
    public bool SectorGrid { get => _state.SectorGrid; set => Toggle(v => _state.SectorGrid = v, _state.SectorGrid, value); }
    public bool ShowRegions { get => _state.ShowRegions; set => Toggle(v => _state.ShowRegions = v, _state.ShowRegions, value); }
    public bool ShowGec { get => _state.ShowGec; set => Toggle(v => _state.ShowGec = v, _state.ShowGec, value); }

    // ---- EDAstro GEC ------------------------------------------------------------------------------------------

    /// <summary>The GEC categories, with how many points each has.</summary>
    public ObservableCollection<GecTypeToggle> GecTypes { get; } = [];
    public string GecStatus { get; private set; } = "";
    public bool GecHasError { get; private set; }

    private async Task LoadGec(bool force)
    {
        if (_gec is null || _gecLoading) return;
        _gecLoading = true;
        GecStatus = force || _gecState.Pois.Count == 0 ? "Reading points of interest from EDAstro…" : GecStatus;
        OnPropertyChanged(nameof(GecStatus));
        try
        {
            _gecState = await _gec.LoadAsync(force);
        }
        finally
        {
            _gecLoading = false;
        }
        GecTypes.Clear();
        foreach (var g in _gecState.Pois.GroupBy(p => p.Type).OrderByDescending(g => g.Count()))
            GecTypes.Add(new GecTypeToggle(g.Key, g.Count(), !_state.HiddenGecTypes.Contains(g.Key), OnGecType));
        var count = _gecState.Pois.Count.ToString("#,0", Inv);
        GecStatus = _gecState.Pois.Count == 0
            ? _gecState.Error is { } e ? $"No points of interest yet: {e}." : "No points of interest yet."
            : $"{count} points, read {_gecState.Fetched?.ToLocalTime():yyyy-MM-dd}" + (_gecState.Error is { } err ? $". Not refreshed: {err}." : "");
        GecHasError = _gecState.Error is not null;
        OnPropertyChanged(nameof(GecStatus));
        OnPropertyChanged(nameof(GecHasError));
        Rebuild();
    }

    private void OnGecType(GecTypeToggle t)
    {
        _state.HiddenGecTypes.Remove(t.Type);
        if (!t.IsShown) _state.HiddenGecTypes.Add(t.Type);
        Save();
        Rebuild();
    }

    private GecPoi? GecOf(MapTarget t) => t.GecId is { } id ? _gecState.Pois.FirstOrDefault(p => p.Id == id) : null;

    /// <summary>0 to 100: how bright the painted galaxy is.</summary>
    public double GalaxyBrightness
    {
        get => _state.GalaxyBrightness * 100;
        set
        {
            var v = Math.Clamp(value / 100, 0, 1);
            if (Math.Abs(v - _state.GalaxyBrightness) < 0.001) return;
            _state.GalaxyBrightness = v;
            OnPropertyChanged();
            Save();
            Rebuild();
        }
    }

    private void Toggle(Action<bool> set, bool old, bool value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (old == value) return;
        set(value);
        OnPropertyChanged(name);
        Save();
        Rebuild();
    }

    private void SetColoring(MapColoring c)
    {
        _state.Coloring = c;
        Mark();
        Save();
        Rebuild();
    }

    private void SetPeriod(MapPeriod p)
    {
        _state.Period = p;
        Mark();
        Save();
        Rebuild();
    }

    private void Mark()
    {
        foreach (var c in Colorings) c.IsActive = (MapColoring)c.Value == _state.Coloring;
        foreach (var p in Periods) p.IsActive = (MapPeriod)p.Value == _state.Period;
        Legend = _state.Coloring == MapColoring.Age
            ?
            [
                new(new SolidColorBrush(AgeColors[1]), "First jumps"),
                new(new SolidColorBrush(AgeColors[3]), "Later"),
                new(new SolidColorBrush(AgeColors[5]), "Latest"),
                new(new SolidColorBrush(GapColor), "Gap in the journal"),
            ]
            :
            [
                new(new SolidColorBrush(DataColors[1]), "Unsold"),
                new(new SolidColorBrush(DataColors[2]), "Sold"),
                new(new SolidColorBrush(DataColors[3]), "Lost"),
                new(new SolidColorBrush(DataColors[0]), "Nothing scanned"),
            ];
        OnPropertyChanged(nameof(Legend));
    }

    public IReadOnlyList<LegendItem> Legend { get; private set; } = [];

    // ---- Building the scene ------------------------------------------------------------------------------------

    private void SoonRebuild()
    {
        if (!_rebuildTimer.IsEnabled) _rebuildTimer.Start();
    }

    /// <summary>The first moment of the chosen period (null: everything).</summary>
    private DateTimeOffset? PeriodStart(DateTimeOffset now) => _state.Period switch
    {
        MapPeriod.Day => now.AddDays(-1),
        MapPeriod.Week => now.AddDays(-7),
        MapPeriod.Month => now.AddDays(-30),
        MapPeriod.SinceSale => LastSale,
        _ => null,
    };

    /// <summary>When exploration data was last sold.</summary>
    private DateTimeOffset? LastSale => _history.Systems.Select(s => s.SoldAt).Where(t => t is not null).DefaultIfEmpty(null).Max();

    private readonly Dictionary<long, SystemScan> _scans = [];

    private SystemScan? ScanOf(long? address) => address is { } a && _scans.TryGetValue(a, out var s) ? s : null;

    private void Rebuild()
    {
        _scans.Clear();
        foreach (var s in _history.Systems)
            if (s.Address is { } a) _scans[a] = s;

        var points = _travel.Points;
        var now = points.Count > 0 ? (points[^1].Time > DateTimeOffset.UtcNow ? points[^1].Time : DateTimeOffset.UtcNow) : DateTimeOffset.UtcNow;
        var start = PeriodStart(now);
        var first = 0;
        if (start is { } from)
            while (first < points.Count && points[first].Time < from) first++;
        var age = _state.Coloring == MapColoring.Age;
        var palette = (age ? AgeColors : DataColors).Append(GapColor).ToArray();
        var gap = palette.Length - 1;

        // Age goes by the order of the jumps, so the path fades evenly from your first jump to your last, however
        // the time between them was spent.
        var count = Math.Max(1, points.Count - first);
        int ColorOf(in TravelPoint p, int index)
        {
            if (age) return Math.Clamp((index - first) * AgeColors.Length / count, 0, AgeColors.Length - 1);
            return ScanOf(p.Address)?.Status switch
            {
                DataStatus.Unsold => 1,
                DataStatus.Sold => 2,
                DataStatus.Lost => 3,
                _ => 0,
            };
        }

        var segments = new List<MapSegment>();
        var dots = new Dictionary<string, MapDot>(StringComparer.OrdinalIgnoreCase);
        double jumped = 0;
        var jumps = 0;
        TravelPoint? farthest = null;
        for (var i = first; i < points.Count; i++)
        {
            var p = points[i];
            var color = ColorOf(p, i);
            if (_state.ShowSystems) dots[p.Address?.ToString(Inv) ?? p.Name] = new MapDot(new MapTarget(p.Name, p.Address, p.X, p.Y, p.Z), color);
            if (farthest is not { } f || Galaxy.DistanceFromSol(p.X, p.Y, p.Z) > Galaxy.DistanceFromSol(f.X, f.Y, f.Z)) farthest = p;
            if (i == first || p.Kind == TravelKind.Arrival) continue;
            var before = points[i - 1];
            var d = p.DistanceTo(before);
            // No ship jumps this far: journal files are missing in between.
            var isGap = p.Kind == TravelKind.Jump && d > 1000;
            if (!isGap)
            {
                jumped += d;
                jumps++;
            }
            if (_state.ShowPath)
                segments.Add(new MapSegment(before.X, before.Z, p.X, p.Z, isGap ? gap : color, isGap || p.Kind == TravelKind.Carrier));
        }

        var route = new List<MapTarget>();
        var routeIndex = 0;
        var marks = new List<MapMark>();
        if (_state.ShowRoute && !_routes.Active.IsEmpty)
        {
            foreach (var stop in _routes.Active.Stops)
                if (stop.Position is { } pos) route.Add(new MapTarget(stop.Name, stop.SystemAddress, pos.X, pos.Y, pos.Z));
            routeIndex = Math.Max(0, _routes.CurrentIndex);
            if (route.Count > 1) marks.Add(new MapMark(route[^1], MapMarkKind.Destination, route[^1].Name, "End of the current route"));
        }
        if (_state.ShowLandmarks)
            foreach (var l in Galaxy.Landmarks)
                marks.Add(new MapMark(new MapTarget(l.System, null, l.X, l.Y, l.Z), MapMarkKind.Landmark, l.Name, l.Note));
        if (_state.ShowGec)
            foreach (var poi in _gecState.Pois)
                if (!_state.HiddenGecTypes.Contains(poi.Type))
                    marks.Add(new MapMark(new MapTarget(poi.Name, null, poi.X, poi.Y, poi.Z, poi.System, poi.Id), MapMarkKind.Poi, poi.Name, poi.Summary));
        if (_state.ShowPins)
            foreach (var pin in _state.Pins)
                marks.Add(new MapMark(new MapTarget(pin.Name, pin.Address, pin.X, pin.Y, pin.Z), MapMarkKind.Pin, pin.Name, "Your pin"));

        var you = points.Count > 0 ? new MapTarget(points[^1].Name, points[^1].Address, points[^1].X, points[^1].Y, points[^1].Z) : null;
        Scene = new GalaxyScene
        {
            Palette = palette,
            Segments = segments,
            Dots = [.. dots.Values],
            Route = route,
            RouteIndex = routeIndex,
            Marks = marks,
            You = you,
            Selected = _state.Selected,
            SectorGrid = _state.SectorGrid,
            GalaxyOpacity = _state.GalaxyBrightness,
            Regions = _state.ShowRegions ? _regions : null,
        };

        // Numbers for the period.
        var visited = dots.Count;
        StatsText = points.Count == 0
            ? "No jumps in the journal yet"
            : $"{jumps.ToString("#,0", Inv)} jumps · {jumped.ToString("#,0", Inv)} ly · {visited.ToString("#,0", Inv)} systems";
        FarthestText = farthest is { } fa ? $"Farthest from Sol: {fa.Name}, {Galaxy.DistanceFromSol(fa.X, fa.Y, fa.Z).ToString("#,0", Inv)} ly" : "";
        YouRegionText = you is not null && _regions?.NameAt(you.X, you.Z) is { } region ? $"You are in {region}" : "";
        OnPropertyChanged(nameof(YouRegionText));
        PeriodNote = _state.Period == MapPeriod.SinceSale && LastSale is null ? "You have not sold exploration data yet: showing everything." : "";
        OnPropertyChanged(nameof(StatsText));
        OnPropertyChanged(nameof(FarthestText));
        OnPropertyChanged(nameof(PeriodNote));
        OnPropertyChanged(nameof(HasPeriodNote));
        OnPropertyChanged(nameof(HasRoute));
        OnPropertyChanged(nameof(HasYou));
        RefreshSelection();
        RefreshSearch();

        if (!_framedOnce && _travel.IsReady)
        {
            _framedOnce = true;
            if (you is not null) FrameTravels();
            else WholeGalaxyCommand.Execute(null);
        }
    }

    public string StatsText { get; private set; } = "";
    public string FarthestText { get; private set; } = "";
    public string YouRegionText { get; private set; } = "";
    public string PeriodNote { get; private set; } = "";
    public bool HasPeriodNote => PeriodNote.Length > 0;
    public bool HasRoute => Scene.Route.Count > 1;
    public bool HasYou => Scene.You is not null;

    // ---- Camera ------------------------------------------------------------------------------------------------

    private void CenterOnYou()
    {
        if (Scene.You is { } you) Camera.FlyTo(you.X, you.Z, Math.Max(Camera.Scale, 0.4));
    }

    private void FrameTravels()
    {
        var pts = Scene.Segments.SelectMany(s => new[] { (s.X1, s.Z1), (s.X2, s.Z2) })
            .Concat(Scene.Dots.Select(d => (d.Target.X, d.Target.Z))).ToList();
        if (Scene.You is { } you) pts.Add((you.X, you.Z));
        if (pts.Count == 0) return;
        Camera.Frame(pts.Min(p => p.Item1), pts.Min(p => p.Item2), pts.Max(p => p.Item1), pts.Max(p => p.Item2));
    }

    private void FrameRoute()
    {
        var r = Scene.Route;
        if (r.Count == 0) return;
        Camera.Frame(r.Min(p => p.X), r.Min(p => p.Z), r.Max(p => p.X), r.Max(p => p.Z));
    }

    // ---- Selection ---------------------------------------------------------------------------------------------

    public MapTarget? Selected => _state.Selected;
    public bool HasSelection => _state.Selected is not null;

    /// <summary>A click on the map (null: empty space).</summary>
    public void Select(MapTarget? target)
    {
        _state.Selected = target;
        Save();
        Scene = new GalaxyScene
        {
            Palette = Scene.Palette, Segments = Scene.Segments, Dots = Scene.Dots, Route = Scene.Route,
            RouteIndex = Scene.RouteIndex, Marks = Scene.Marks, You = Scene.You, Selected = target,
            SectorGrid = Scene.SectorGrid, GalaxyOpacity = Scene.GalaxyOpacity, Regions = Scene.Regions,
        };
        RefreshSelection();
    }

    public string SelectedName { get; private set; } = "";
    public string SelectedWhat { get; private set; } = "";
    public string SelectedCoords { get; private set; } = "";
    public string FromYouText { get; private set; } = "";
    public string FromSolText { get; private set; } = "";
    public string FromCoreText { get; private set; } = "";
    public string VisitsText { get; private set; } = "";
    public string DataText { get; private set; } = "";
    public bool HasDataText => DataText.Length > 0;
    public bool IsPinned { get; private set; }
    /// <summary>The system, when the selection is a named point of interest in it.</summary>
    public string SelectedSystem { get; private set; } = "";
    public bool HasSelectedSystem => SelectedSystem.Length > 0;
    public string RegionText { get; private set; } = "";
    public string GecSummary { get; private set; } = "";
    public string GecUrl { get; private set; } = "";
    public bool IsGec => GecUrl.Length > 0;
    public string PinLabel => IsPinned ? "Unpin" : "Pin";

    private void RefreshSelection()
    {
        var t = _state.Selected;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
        if (t is null) return;
        SelectedName = t.Name;
        var landmark = Galaxy.Landmarks.FirstOrDefault(l => string.Equals(l.System, t.Name, StringComparison.OrdinalIgnoreCase));
        var destination = Scene.Route.Count > 1 && Same(Scene.Route[^1], t);
        var you = Scene.You is { } y && Same(y, t);
        var gec = GecOf(t);
        SelectedWhat = gec is not null ? gec.Type + (gec.Type2 is { } t2 ? " · " + t2 : "") + (gec.Rare ? " · rare" : "")
            : you ? "You are here"
            : landmark is not null ? landmark.Note
            : destination ? "End of the current route"
            : Scene.Route.Any(r => Same(r, t)) ? "On the current route"
            : "";
        SelectedSystem = t.System is { } sys && !string.Equals(sys, t.Name, StringComparison.OrdinalIgnoreCase) ? sys : "";
        RegionText = _regions?.NameAt(t.X, t.Z) ?? "—";
        GecSummary = gec?.Summary ?? "";
        GecUrl = gec?.Url ?? "";
        SelectedCoords = $"{t.X.ToString("#,0", Inv)} / {t.Y.ToString("#,0", Inv)} / {t.Z.ToString("#,0", Inv)}";
        FromYouText = Scene.You is { } me && !you ? Ly(Dist(me, t)) : "—";
        FromSolText = Ly(Galaxy.DistanceFromSol(t.X, t.Y, t.Z));
        FromCoreText = Ly(Galaxy.DistanceFromCore(t.X, t.Y, t.Z));

        var visits = _travel.Points.Where(p => t.Address is { } a && p.Address is { } b ? a == b : string.Equals(p.Name, t.SystemName, StringComparison.OrdinalIgnoreCase)).ToList();
        VisitsText = visits.Count == 0 ? "Not visited"
            : visits.Count == 1 ? $"Visited {visits[0].Time.ToLocalTime():yyyy-MM-dd}"
            : $"{visits.Count} visits, last {visits[^1].Time.ToLocalTime():yyyy-MM-dd}";
        var scan = ScanOf(t.Address ?? visits.FirstOrDefault().Address);
        DataText = scan is null || scan.Status == DataStatus.None ? ""
            : scan.Status switch
            {
                DataStatus.Unsold => $"Unsold data ≈ {Format.CreditsShort(scan.Value)}",
                DataStatus.Sold => $"Data sold {scan.SoldAt?.ToLocalTime():yyyy-MM-dd}",
                _ => "Data lost",
            } + (scan.BodyCount is { } n ? $" · {scan.ScannedCount}/{n} bodies" : "");
        IsPinned = _state.Pins.Any(p => Same(p, t));
        foreach (var name in new[]
                 {
                     nameof(SelectedName), nameof(SelectedWhat), nameof(SelectedCoords), nameof(FromYouText), nameof(FromSolText),
                     nameof(FromCoreText), nameof(VisitsText), nameof(DataText), nameof(HasDataText), nameof(IsPinned), nameof(PinLabel),
                     nameof(SelectedSystem), nameof(HasSelectedSystem), nameof(RegionText), nameof(GecSummary), nameof(IsGec), nameof(GecUrl),
                 })
            OnPropertyChanged(name);
    }

    private void TogglePin()
    {
        if (_state.Selected is not { } t) return;
        var pin = _state.Pins.FirstOrDefault(p => Same(p, t));
        if (pin is not null) _state.Pins.Remove(pin);
        else _state.Pins.Add(new MapPin(t.SystemName, t.Address, t.X, t.Y, t.Z, DateTimeOffset.UtcNow));
        if (pin is null && !_state.ShowPins)
        {
            _state.ShowPins = true;
            OnPropertyChanged(nameof(ShowPins));
        }
        Save();
        Rebuild();
    }

    private static bool Same(MapTarget a, MapTarget b) =>
        a.GecId is { } g && b.GecId is { } h ? g == h
        : a.Address is { } x && b.Address is { } y ? x == y
        : string.Equals(a.SystemName, b.SystemName, StringComparison.OrdinalIgnoreCase);

    private static bool Same(MapPin a, MapTarget b) =>
        a.Address is { } x && b.Address is { } y ? x == y : string.Equals(a.Name, b.SystemName, StringComparison.OrdinalIgnoreCase);

    private static double Dist(MapTarget a, MapTarget b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));

    private static string Ly(double ly) => ly.ToString(ly < 100 ? "#,0.##" : "#,0", Inv) + " ly";

    // ---- Search ------------------------------------------------------------------------------------------------

    public string SearchText
    {
        get => _search;
        set
        {
            if (!Set(ref _search, value)) return;
            RefreshSearch();
        }
    }

    public ObservableCollection<MapSearchHit> SearchHits { get; } = [];
    public bool HasSearchHits => SearchHits.Count > 0;

    private void RefreshSearch()
    {
        SearchHits.Clear();
        var q = _search.Trim();
        if (q.Length >= 2)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IEnumerable<MapSearchHit> All()
            {
                foreach (var m in Scene.Marks.Where(m => m.Kind != MapMarkKind.Poi))
                    yield return new(m.Target, m.Kind switch { MapMarkKind.Pin => "Pin", MapMarkKind.Destination => "Route end", _ => "Landmark" });
                foreach (var poi in _gecState.Pois)
                {
                    yield return new(new MapTarget(poi.Name, null, poi.X, poi.Y, poi.Z, poi.System, poi.Id), "GEC");
                }
                foreach (var l in Galaxy.Landmarks) yield return new(new MapTarget(l.System, null, l.X, l.Y, l.Z), "Landmark");
                foreach (var r in Scene.Route) yield return new(r, "Route");
                for (var i = _travel.Points.Count - 1; i >= 0; i--)
                {
                    var p = _travel.Points[i];
                    yield return new(new MapTarget(p.Name, p.Address, p.X, p.Y, p.Z), "Visited");
                }
            }
            foreach (var hit in All()
                         .Where(h => h.Target.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                     || h.Target.System?.Contains(q, StringComparison.OrdinalIgnoreCase) == true)
                         .OrderBy(h => h.Target.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            {
                if (!seen.Add(hit.Target.Name)) continue;
                SearchHits.Add(hit);
                if (SearchHits.Count == 8) break;
            }
        }
        OnPropertyChanged(nameof(HasSearchHits));
    }

    /// <summary>A search hit was chosen: select it and fly there.</summary>
    public void Choose(MapSearchHit hit)
    {
        Select(hit.Target);
        Camera.FlyTo(hit.Target.X, hit.Target.Z, Math.Max(Camera.Scale, 0.5));
        SearchText = "";
    }

    // ---- Saving ------------------------------------------------------------------------------------------------

    private void Save()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        _saveTimer.Stop();
        SavedState.Save(StateFile, _state);
    }
}
