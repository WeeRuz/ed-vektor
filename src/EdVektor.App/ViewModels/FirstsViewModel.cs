using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>Which of your firsts the list shows.</summary>
public enum FirstWhich { All, Discovered, Mapped, Footfall }

/// <summary>Which kind of body the list shows.</summary>
public enum FirstType { All, Stars, EarthLike, Water, Ammonia, Terraformable, GasGiants, Landable }


/// <summary>
/// Commander › Discoveries › Firsts: every body you were first to discover, first to map or first to set foot on, over
/// your whole career (as far as the journal goes back). Filters, order and the search are saved between runs.
/// </summary>
public sealed class FirstsViewModel : ObservableObject
{
    private const string StateFile = "discoveries-firsts.json";

    private readonly ExplorationHistoryService _history;
    private readonly DiscoveryLogService _log;
    private readonly ExobiologyService _exobiology;
    private readonly Debounce _rebuild;
    private List<FirstRow> _all = [];
    private bool _built;
    private FirstWhich _which;
    private FirstType _type;
    private string _search;

    public FirstsViewModel(ExplorationHistoryService history, DiscoveryLogService log, ExobiologyService exobiology)
    {
        _history = history;
        _log = log;
        _exobiology = exobiology;
        var saved = SavedState.Load<Saved>(StateFile);
        _which = saved?.Which ?? FirstWhich.All;
        _type = saved?.Type ?? FirstType.All;
        _search = saved?.Search ?? "";
        Whiches =
        [
            Which(FirstWhich.All, "All"),
            Which(FirstWhich.Discovered, "Discovered"),
            Which(FirstWhich.Mapped, "Mapped"),
            Which(FirstWhich.Footfall, "Footfall"),
        ];
        Types =
        [
            Type(FirstType.All, "Any body"),
            Type(FirstType.Stars, "Stars"),
            Type(FirstType.EarthLike, "Earth-like"),
            Type(FirstType.Water, "Water"),
            Type(FirstType.Ammonia, "Ammonia"),
            Type(FirstType.Terraformable, "Terraformable"),
            Type(FirstType.GasGiants, "Gas giants"),
            Type(FirstType.Landable, "Landable"),
        ];
        Sort = new ColumnSort<FirstRow>("firsts", Show,
            new("When", r => r.When, DescendingFirst: true),
            new("Body", r => r.Name),
            new("System", r => r.SystemName),
            new("Type", r => r.TypeText),
            new("First", r => r.FirstRank),
            new("Value", r => r.Value, DescendingFirst: true),
            new("Data", r => (int)r.System.Status)).Start("When", descending: true);
        ClearSearchCommand = new RelayCommand(() => Search = "");
        _rebuild = new Debounce(TimeSpan.FromSeconds(1), Rebuild);
        history.Changed += OnChanged;
        log.Changed += OnChanged;
        exobiology.Changed += OnChanged;
        Rebuild();
    }

    private sealed record Saved(FirstWhich Which, FirstType Type, string? Search);

    private SegmentChoice Which(FirstWhich w, string label) => new(label, () => _which == w, () => WhichFilter = w);
    private SegmentChoice Type(FirstType t, string label) => new(label, () => _type == t, () => TypeFilter = t);

    public ObservableCollection<FirstRow> Bodies { get; } = [];
    public IReadOnlyList<SegmentChoice> Whiches { get; }
    public IReadOnlyList<SegmentChoice> Types { get; }
    /// <summary>The column the list is sorted by (click a heading); newest first until one is chosen.</summary>
    public ColumnSort<FirstRow> Sort { get; }
    public RelayCommand ClearSearchCommand { get; }

    public FirstWhich WhichFilter { get => _which; set { if (Set(ref _which, value)) Changed(); } }
    public FirstType TypeFilter { get => _type; set { if (Set(ref _type, value)) Changed(); } }

    public string Search
    {
        get => _search;
        set
        {
            if (!Set(ref _search, value ?? "")) return;
            OnPropertyChanged(nameof(HasSearch));
            Changed();
        }
    }

    public bool HasSearch => _search.Length > 0;

    public bool IsLoading => !_history.IsReady || !_log.IsReady || !_exobiology.IsReady;
    public bool HasBodies => !IsLoading && Bodies.Count > 0;
    public bool HasNone => !IsLoading && Bodies.Count == 0;
    public string NoneText => _all.Count == 0
        ? "No firsts yet. Every body nobody had scanned, mapped or set foot on before you shows up here."
        : "None of your firsts match.";

    public string DiscoveredText { get; private set; } = "";
    public string DiscoveredDetail { get; private set; } = "";
    public string MappedText { get; private set; } = "";
    public string FootfallText { get; private set; } = "";
    public string NotableText { get; private set; } = "";
    public string ShownText { get; private set; } = "";

    private void Changed()
    {
        SavedState.Save(StateFile, new Saved(_which, _type, _search));
        Show();
    }

    private void OnChanged()
    {
        if (!_built || IsLoading) _rebuild.Now();
        else _rebuild.Later();
    }

    private void Rebuild()
    {
        if (IsLoading)
        {
            _built = false;
            _all = [];
        }
        else
        {
            _built = true;
            _all = Build(_history.Systems, _log.Log.Footfalls, _exobiology.Tracker.Analysed);
        }
        var discovered = _all.Where(r => r.IsFirstDiscovered).ToList();
        DiscoveredText = $"{discovered.Count:#,0}";
        DiscoveredDetail = $"{discovered.Count(r => r.Body.IsStar):#,0} stars · {discovered.Count(r => r.Body.IsPlanet):#,0} planets";
        MappedText = $"{_all.Count(r => r.IsFirstMapped):#,0}";
        FootfallText = $"{_all.Count(r => r.IsFirstFootfall):#,0}";
        var notable = new List<string>();
        foreach (var (type, one, many) in new[] { (FirstType.EarthLike, "Earth-like", "Earth-likes"), (FirstType.Water, "water world", "water worlds"), (FirstType.Ammonia, "ammonia world", "ammonia worlds") })
        {
            var n = _all.Count(r => Is(type, r.Body));
            if (n > 0) notable.Add($"{n} {(n == 1 ? one : many)}");
        }
        NotableText = notable.Count == 0 ? "" : string.Join(" · ", notable);
        Show();
    }

    private void Show()
    {
        foreach (var (choice, w) in Whiches.Zip(Enum.GetValues<FirstWhich>())) choice.Count = _all.Count(r => Keeps(w, r));
        var byWhich = _all.Where(r => Keeps(_which, r)).ToList();
        foreach (var (choice, t) in Types.Zip(Enum.GetValues<FirstType>())) choice.Count = byWhich.Count(r => Is(t, r.Body));
        IEnumerable<FirstRow> shown = byWhich.Where(r => Is(_type, r.Body));
        var q = _search.Trim();
        if (q.Length > 0)
            shown = shown.Where(r => r.FullName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.TypeText.Contains(q, StringComparison.OrdinalIgnoreCase));
        shown = Sort.Apply(shown.OrderByDescending(r => r.When));
        Bodies.Clear();
        foreach (var r in shown) Bodies.Add(r);
        ShownText = Bodies.Count == _all.Count ? "" : $"{Bodies.Count:#,0} of {_all.Count:#,0}";
        foreach (var c in Whiches.Concat(Types)) c.Refresh();
        OnPropertyChanged(string.Empty);
    }

    private static bool Keeps(FirstWhich w, FirstRow r) => w switch
    {
        FirstWhich.Discovered => r.IsFirstDiscovered,
        FirstWhich.Mapped => r.IsFirstMapped,
        FirstWhich.Footfall => r.IsFirstFootfall,
        _ => true,
    };

    internal static bool Is(FirstType t, ScannedBody b) => t switch
    {
        FirstType.Stars => b.IsStar,
        FirstType.EarthLike => b.PlanetClass is "Earthlike body",
        FirstType.Water => b.PlanetClass is "Water world",
        FirstType.Ammonia => b.PlanetClass is "Ammonia world",
        FirstType.Terraformable => b.Terraformable,
        FirstType.GasGiants => b.PlanetClass?.Contains("gas giant", StringComparison.OrdinalIgnoreCase) == true,
        FirstType.Landable => b.IsPlanet && b.Landable,
        _ => true,
    };

    /// <summary>Every body with a first of yours, from the scans, your footfalls and the species you analysed.</summary>
    internal static List<FirstRow> Build(IEnumerable<SystemScan> systems, IEnumerable<Footfall> footfalls, IEnumerable<BioRecord> analysed)
    {
        var stepped = new Dictionary<(long, int), DateTimeOffset>();
        foreach (var f in footfalls) stepped.TryAdd((f.SystemAddress, f.BodyId), f.Timestamp);
        // Analysing a species there means you were on foot there too (older journals may lack the Disembark).
        var sampled = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in analysed.Where(r => r.FirstFootfall)) sampled.TryAdd(r.Body, r.Timestamp);

        var rows = new List<FirstRow>();
        foreach (var s in systems)
        {
            foreach (var b in s.Scanned)
            {
                if (!b.IsStar && !b.IsPlanet) continue;
                DateTimeOffset? foot = null;
                if (b.WasFootfalled == false)
                {
                    if (s.Address is { } sa && stepped.TryGetValue((sa, b.BodyId), out var t)) foot = t;
                    else if (sampled.TryGetValue(b.Name, out var t2)) foot = t2;
                }
                var row = new FirstRow(s, b, foot);
                if (row.IsFirstDiscovered || row.IsFirstMapped || row.IsFirstFootfall) rows.Add(row);
            }
        }
        return rows;
    }
}

/// <summary>A body you were first to discover, map or set foot on.</summary>
public sealed class FirstRow
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public FirstRow(SystemScan system, ScannedBody body, DateTimeOffset? footfall)
    {
        System = system;
        Body = body;
        FootfallAt = footfall;
        IsFirstDiscovered = body.FirstDiscovery;
        IsFirstMapped = body.Mapped && body.FirstMapping;
        IsFirstFootfall = footfall is not null;
        When = new[] { IsFirstDiscovered ? body.ScannedAt : null, IsFirstMapped ? body.MappedAt : null, footfall }
            .Where(t => t is not null).Select(t => t!.Value).DefaultIfEmpty(system.LastVisit).Min();
        Value = body.Value;
        TypeText = body.IsStar ? CurrentSystemViewModel.StarTypeText(body) : CurrentSystemViewModel.PlanetTypeText(body.PlanetClass);
    }

    public SystemScan System { get; }
    public ScannedBody Body { get; }
    public DateTimeOffset? FootfallAt { get; }
    public bool IsFirstDiscovered { get; }
    public bool IsFirstMapped { get; }
    public bool IsFirstFootfall { get; }
    /// <summary>When the first of your firsts here happened.</summary>
    public DateTimeOffset When { get; }
    public long Value { get; }
    /// <summary>What kind of first it is, for sorting: discovered, mapped, footfall.</summary>
    public int FirstRank => IsFirstDiscovered ? 0 : IsFirstMapped ? 1 : 2;

    public string FullName => Body.Name;
    public string SystemName => System.Name;
    public string Name => Body.Name.StartsWith(System.Name + " ", StringComparison.OrdinalIgnoreCase) ? Body.Name[(System.Name.Length + 1)..] : Body.Name;
    public string TypeText { get; }
    public string WhenText => When.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public string ValueText => Format.CreditsShort(Value);
    public bool IsTerraformable => Body.IsPlanet && Body.Terraformable;
    public bool IsNotable => FirstsViewModel.Is(FirstType.EarthLike, Body) || FirstsViewModel.Is(FirstType.Water, Body) || FirstsViewModel.Is(FirstType.Ammonia, Body);

    public string DataText => System.Status switch
    {
        DataStatus.Unsold => "UNSOLD",
        DataStatus.Sold => "SOLD",
        DataStatus.Lost => "LOST",
        _ => "",
    };
    public bool IsUnsold => System.Status == DataStatus.Unsold;
    public bool IsSold => System.Status == DataStatus.Sold;
    public bool IsLost => System.Status == DataStatus.Lost;
    public string DataTip => System.Status switch
    {
        DataStatus.Unsold => "Not sold yet: your name goes on it when you sell, unless someone else sells first",
        DataStatus.Sold => "Sold: your name is on it",
        DataStatus.Lost => "Lost when you died before selling",
        _ => "",
    };
}
