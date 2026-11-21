using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Controls;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Exploration › Current system: the system you are in, drawn as a strip of its bodies, the bodies as a list with
/// value and signals, and the selected body in detail. Everything comes from the journal and updates live.
/// </summary>
public sealed class CurrentSystemViewModel : ObservableObject
{
    /// <summary>The selected body, kept between runs.</summary>
    public const string StateFile = "exploration-current.json";

    /// <summary>A planet worth at least this much once mapped is marked "worth mapping".</summary>
    public const long WorthMapping = 300_000;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly CurrentSystemService _system;
    private readonly JournalService _journal;
    private BodyRowViewModel? _selected;
    private SelectedBody? _saved;

    /// <param name="Address">The system's address (or null when the journal did not give one).</param>
    public sealed record SelectedBody(long? Address, string System, int BodyId);

    public CurrentSystemViewModel(CurrentSystemService system, JournalService journal)
    {
        _system = system;
        _journal = journal;
        _saved = SavedState.Load<SelectedBody>(StateFile);
        system.Changed += Rebuild;
        journal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(JournalService.State)) RaiseState();
        };
        Rebuild();
    }

    public ObservableCollection<BodyRowViewModel> Rows { get; } = [];
    public ObservableCollection<StripColumn> Strip { get; } = [];

    public bool IsLoading => !_system.IsReady && _journal.State != JournalState.NotFound;
    public bool IsNotFound => _journal.State == JournalState.NotFound;
    public bool HasSystem => _system.IsReady && _system.Current is not null;
    public bool HasNoSystem => _system.IsReady && _system.Current is null && !IsNotFound;
    public bool HasBodies => Rows.Count > 0;
    public bool HasNoBodies => HasSystem && Rows.Count == 0;

    private SystemScan? Sys => _system.Current;

    public string SystemName => Sys?.Name ?? "";

    public string ArrivedText => Sys is { } s
        ? "Arrived " + s.Arrived.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv)
          + (s.HonkProgress is { } p ? $"  ·  discovery scan revealed {p * 100:0}%" : "  ·  no discovery scan yet")
        : "";

    /// <summary>The main star in words.</summary>
    public string MainStarText => Sys?.Scanned.Where(b => b.IsStar).OrderBy(b => b.DistanceLs).ThenBy(b => b.BodyId).FirstOrDefault() is { } star
        ? StarTypeText(star)
        : "";

    // ---- Bodies found ----

    public string BodiesText => Sys switch
    {
        null => "",
        { AllBodiesFound: true, BodyCount: { } n } => $"All {n} scanned",
        { BodyCount: { } n } s => $"{Math.Min(s.ScannedCount, n)} of {n} scanned",
        { } s => $"{s.ScannedCount} scanned",
    };

    public string BodiesCaption => Sys switch
    {
        null => "",
        { BodyCount: null } => "Use the discovery scanner to count the bodies",
        { AllBodiesFound: true } => "Every body found  ·  +1,000 CR each",
        { BodyCount: { } n } s when n > s.ScannedCount => $"{n - s.ScannedCount} left to find in the FSS",
        _ => "",
    };

    public double BodiesProgress => Sys is { BodyCount: > 0 and var n } s ? Math.Min(1, s.ScannedCount / (double)n!) * 100 : 0;
    public bool AllFound => Sys?.AllBodiesFound == true || Sys is { BodyCount: { } n } s && s.ScannedCount >= n;

    // ---- Value ----

    public string ValueText => Sys is { } s ? "≈ " + Format.CreditsShort(s.Value) : "";

    public string ValueCaption
    {
        get
        {
            if (Sys is not { } s) return "";
            var all = s.ValueIfMapped;
            return all > s.Value ? "≈ " + Format.CreditsShort(all) + " with every planet mapped" : "Everything worth having is in";
        }
    }

    // ---- Discoveries ----

    public string FirstText => Sys is { } s ? $"{s.Scanned.Count(b => b.FirstDiscovery)} of {s.ScannedCount}" : "";
    public bool HasFirsts => Sys?.Scanned.Any(b => b.FirstDiscovery) == true;

    public string FirstCaption
    {
        get
        {
            if (Sys is not { } s) return "";
            var mapped = s.Scanned.Count(b => b.Mapped);
            var firstMapped = s.Scanned.Count(b => b.Mapped && b.FirstMapping);
            if (mapped == 0) return HasFirsts ? "First discovered by you" : "Already discovered by others";
            return $"{mapped} mapped  ·  {firstMapped} first mapped";
        }
    }

    // ---- Signals ----

    public string SignalsText
    {
        get
        {
            if (Sys is not { } s) return "";
            var bio = s.Bodies.Values.Sum(b => b.BioSignals);
            var geo = s.Bodies.Values.Sum(b => b.GeoSignals);
            return $"{bio} bio  ·  {geo} geo";
        }
    }

    public string SignalsCaption
    {
        get
        {
            if (Sys is not { } s) return "";
            var bioBodies = s.Bodies.Values.Count(b => b.BioSignals > 0);
            var parts = new List<string>();
            if (bioBodies > 0) parts.Add(bioBodies == 1 ? "on 1 body" : $"on {bioBodies} bodies");
            var groups = s.Signals.GroupBy(x => SignalKind(x.Type)).OrderByDescending(g => g.Count())
                .Select(g => $"{g.Count()} {(g.Count() == 1 ? g.Key : Plural(g.Key))}").ToList();
            if (groups.Count > 0) parts.Add(string.Join(", ", groups));
            else if (s.NonBodyCount is > 0 and var n) parts.Add($"{n} other signals");
            return parts.Count > 0 ? string.Join("  ·  ", parts) : "No other signals";
        }
    }

    /// <summary>Bodies the discovery scan counted that are not scanned yet.</summary>
    public string UnscannedText => Sys is { BodyCount: { } n } s && n > s.ScannedCount
        ? $"+{n - s.ScannedCount} not scanned"
        : "";
    public bool HasUnscanned => UnscannedText.Length > 0;

    // ---- Selection ----

    public BodyRowViewModel? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            if (_selected is not null) _selected.IsSelected = false;
            _selected = value;
            if (value is not null) value.IsSelected = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelected));
            if (value is not null && Sys is { } s && new SelectedBody(s.Address, s.Name, value.Body.BodyId) is var now && now != _saved)
            {
                _saved = now;
                SavedState.Save(StateFile, _saved);
            }
        }
    }

    public bool HasSelected => _selected is not null;

    public void Select(BodyRowViewModel row) => Selected = row;

    // ---- Building ----

    private void Rebuild()
    {
        var keep = _selected?.Body.BodyId;
        _selected = null;
        Rows.Clear();
        Strip.Clear();

        if (Sys is { } sys)
        {
            foreach (var row in Order(sys)) Rows.Add(row);
            foreach (var col in Columns()) Strip.Add(col);

            // The body selected before (in this system), the one saved from the last run, or the main star.
            var savedHere = _saved is { } s && (s.Address is not null ? s.Address == sys.Address : s.System == sys.Name) ? s.BodyId : (int?)null;
            var want = keep ?? savedHere;
            var pick = Rows.FirstOrDefault(r => r.Body.BodyId == want) ?? Rows.FirstOrDefault();
            _selected = null;
            Selected = pick;
        }
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelected));
        RaiseState();
    }

    /// <summary>Bodies in the order of the system map: each star, its planets, each planet followed by its moons.</summary>
    private List<BodyRowViewModel> Order(SystemScan sys) =>
        BodyOrder.Of(sys).Select(o => new BodyRowViewModel(o.Body, o.Designation, sys, o.Depth, this)).ToList();

    /// <summary>
    /// The strip: a column for every star, and for every planet with its moons below it. A gap before each star, and
    /// before planets that circle several stars ("AB 1").
    /// </summary>
    private IEnumerable<StripColumn> Columns()
    {
        var rows = Rows.ToList();
        var used = new HashSet<BodyRowViewModel>();
        string? group = null;
        foreach (var row in rows)
        {
            if (used.Contains(row)) continue;
            var d = row.Designation;
            var startsGroup = group is not null && (row.Body.IsStar || d.Parsed && d.Stars != group && d.Stars.Length > 1);
            group = d.Stars;
            if (row.Body.IsStar)
            {
                yield return new StripColumn(row, [], true, startsGroup);
                continue;
            }
            // Its moons: the rows named after it ("AB 3 a" under "AB 3").
            var moons = d.Parsed && !d.IsMoon
                ? rows.Where(r => r != row && r.Designation is { Parsed: true, IsMoon: true } m && m.PlanetKey == d.PlanetKey).ToList()
                : [];
            used.UnionWith(moons);
            yield return new StripColumn(row, moons, false, startsGroup);
        }
    }

    private void RaiseState()
    {
        foreach (var name in new[]
                 {
                     nameof(IsLoading), nameof(IsNotFound), nameof(HasSystem), nameof(HasNoSystem), nameof(HasBodies), nameof(HasNoBodies),
                     nameof(SystemName), nameof(ArrivedText), nameof(MainStarText), nameof(BodiesText), nameof(BodiesCaption),
                     nameof(BodiesProgress), nameof(AllFound), nameof(ValueText), nameof(ValueCaption), nameof(FirstText),
                     nameof(HasFirsts), nameof(FirstCaption), nameof(SignalsText), nameof(SignalsCaption), nameof(UnscannedText),
                     nameof(HasUnscanned),
                 })
            OnPropertyChanged(name);
    }

    // ---- Words ----

    internal static string StarTypeText(ScannedBody b)
    {
        var name = RouteStopRow.StarName(b.StarType);
        var spectral = b.StarType is { Length: <= 2 } t && b.Subclass is { } sub && t != "N" && t != "H"
            ? $"{t}{sub} {b.Luminosity}".Trim()
            : b.Luminosity ?? "";
        if (spectral.Length == 0 || name.StartsWith("White dwarf")) return name;
        // "K2 Va" says more than "K star · K2 Va".
        return name == b.StarType + " star" ? spectral + " star" : $"{name} · {spectral}";
    }

    internal static string PlanetTypeText(string? c) => c switch
    {
        null => "",
        "Earthlike body" => "Earth-like world",
        "Water world" => "Water world",
        "Ammonia world" => "Ammonia world",
        "High metal content body" => "High metal content",
        "Metal rich body" => "Metal-rich",
        "Rocky body" => "Rocky",
        "Rocky ice body" => "Rocky ice",
        "Icy body" => "Icy",
        "Water giant" => "Water giant",
        "Helium rich gas giant" => "Helium-rich gas giant",
        "Helium gas giant" => "Helium gas giant",
        "Gas giant with water based life" => "Gas giant, water-based life",
        "Gas giant with ammonia based life" => "Gas giant, ammonia-based life",
        _ when c.StartsWith("Sudarsky class ") => "Class " + c["Sudarsky class ".Length..].Replace(" gas giant", "") + " gas giant",
        _ => c,
    };

    private static string SignalKind(string type) => type switch
    {
        "FleetCarrier" or "SquadronCarrier" => "carrier",
        "Outpost" or "Station" or "Installation" or "Megaship" or "Titan" or "AsteroidBase" or "Dock" => "station",
        _ when type.StartsWith("Station") => "station",
        "USS" => "USS",
        "NavBeacon" => "nav beacon",
        "ResourceExtraction" => "extraction site",
        "Combat" => "conflict zone",
        "Codex" => "notable phenomenon",
        _ => "other",
    };

    private static string Plural(string word) => word switch
    {
        "USS" or "other" => word,
        _ => word + "s",
    };
}

/// <summary>A column of the system strip: a star, or a planet with its moons under it.</summary>
/// <param name="StartsGroup">Leaves a gap before it (a new star, or the first planets after the stars).</param>
public sealed record StripColumn(BodyRowViewModel Top, IReadOnlyList<BodyRowViewModel> Moons, bool IsStar, bool StartsGroup)
{
    public bool HasMoons => Moons.Count > 0;
}

/// <summary>One body: a row in the list, a disc in the strip and, when selected, the details.</summary>
public sealed class BodyRowViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly CurrentSystemViewModel _owner;
    private bool _isSelected;

    public BodyRowViewModel(ScannedBody body, Designation designation, SystemScan sys, int depth, CurrentSystemViewModel owner)
    {
        Body = body;
        Designation = designation;
        Depth = depth;
        _owner = owner;
        ShortName = body.Name.Equals(sys.Name, StringComparison.OrdinalIgnoreCase) ? "Main star"
            : body.Name.StartsWith(sys.Name + " ", StringComparison.OrdinalIgnoreCase) ? body.Name[(sys.Name.Length + 1)..]
            : body.Name;
        Look = BodyLook.For(body);
        SelectCommand = new RelayCommand(() => _owner.Select(this));
    }

    public ScannedBody Body { get; }
    public Designation Designation { get; }
    public int Depth { get; }
    public string ShortName { get; }
    public string FullName => Body.Name;
    public BodyLook Look { get; }
    public RelayCommand SelectCommand { get; }

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>Indent in the list for moons.</summary>
    public Avalonia.Thickness Indent => new(Math.Min(Depth, 4) * 14, 0, 0, 0);
    public bool IsChild => Depth > 0;

    /// <summary>Indent in the strip, for a moon of a moon.</summary>
    public Avalonia.Thickness MoonIndent => new(Math.Max(0, Depth - 2) * 10, 0, 0, 0);

    // ---- Sizes in the strip ----

    /// <summary>Disc size in the strip: stars by solar radii, planets by kilometres, on a log scale.</summary>
    public double StripDiameter
    {
        get
        {
            var b = Body;
            if (b.IsStar)
            {
                if (Look.Kind is DiscKind.BlackHole or DiscKind.Neutron) return 30;
                if (Look.Kind is DiscKind.WhiteDwarf) return 20;
                var solar = Math.Max(b.RadiusKm / 695_700, 0.05);
                return Math.Clamp(32 + 14 * Math.Log10(solar), 20, 58);
            }
            var d = Math.Clamp(8 + 7 * Math.Log(b.RadiusKm / 1000 + 1), 10, 46);
            return b.IsMoon ? Math.Max(8, d * 0.85) : d;
        }
    }

    // ---- Columns ----

    public string TypeText => Body.IsStar ? CurrentSystemViewModel.StarTypeText(Body) : CurrentSystemViewModel.PlanetTypeText(Body.PlanetClass);

    public string DistanceText => Body.DistanceLs < 0.5 ? "arrival" : Body.DistanceLs.ToString("#,0", Inv) + " ls";

    public string ValueText => Format.CreditsShort(Body.Value);

    /// <summary>Mapped value: what it is worth once mapped (or what you got for mapping it).</summary>
    public string MappedText => Body.MappedValue is { } v ? Format.CreditsShort(v) : "";

    public string GravityText => Body.IsPlanet && Body.Gravity is { } g ? g.ToString(g < 10 ? "0.00" : "0.0", Inv) + " g" : "";
    public string TemperatureText => Body.TemperatureK is { } t ? t.ToString("#,0", Inv) + " K" : "";

    /// <summary>The classes and terraformables explorers go for.</summary>
    public bool IsValuableType => Body.PlanetClass is "Earthlike body" or "Water world" or "Ammonia world" || Body.Terraformable;

    public bool IsWorthMapping => !Body.Mapped && Body.MappedValue >= CurrentSystemViewModel.WorthMapping;
    public bool IsMapped => Body.Mapped;
    public bool IsFirstDiscovery => Body.FirstDiscovery;
    public bool IsFirstMapped => Body.Mapped && Body.FirstMapping;
    public bool IsTerraformable => Body.Terraformable;
    public bool IsLandable => Body.Landable;
    public bool IsFirstFootfall => Body.Landable && Body.WasFootfalled == false;
    public bool HasBio => Body.BioSignals > 0;
    public bool HasGeo => Body.GeoSignals > 0;

    public string BioText
    {
        get
        {
            var done = Body.Organics.Values.Count(o => o.Stage >= 3);
            return done > 0 ? $"BIO {done}/{Body.BioSignals}" : $"BIO {Body.BioSignals}";
        }
    }

    public bool IsBioDone => HasBio && Body.Organics.Values.Count(o => o.Stage >= 3) >= Body.BioSignals;

    public string GeoText => $"GEO {Body.GeoSignals}";

    public string BioTip => Body.Genuses.Count > 0
        ? string.Join(", ", Body.Genuses)
        : "Biological signals. Map the body to see which genera.";

    public string MappedTip => Body.ProbesUsed is { } p && Body.EfficiencyTarget is { } t
        ? $"Mapped by you with {p} probes (target {t}){(p <= t ? ", efficient" : "")}"
        : "Mapped by you";

    // ---- Details ----

    public string DiscoveryText => Body.FirstDiscovery ? "First discovered by you" : "Discovered before you";
    public string MappingText => Body.IsStar ? ""
        : Body.Mapped ? (Body.FirstMapping ? "First mapped by you" : "Mapped by you") + (Body.MappedEfficiently ? " · efficient" : "")
        : !Body.WasMapped ? "Not mapped by anyone yet"
        : "Not mapped by you";

    /// <summary>Facts for the details card, as label and value.</summary>
    public IReadOnlyList<Fact> Facts
    {
        get
        {
            var b = Body;
            var f = new List<Fact>
            {
                new("Distance", b.DistanceLs < 0.5 ? "Arrival star" : b.DistanceLs.ToString("#,0", Inv) + " ls from arrival"),
                new("Value now", "≈ " + Format.Credits(b.Value)),
            };
            if (b.MappedValue is { } mv) f.Add(new(b.Mapped ? "Mapped value" : "If mapped", "≈ " + Format.Credits(mv)));
            if (b.IsStar)
            {
                f.Add(new("Mass", b.Mass.ToString("0.00##", Inv) + " solar masses"));
                f.Add(new("Radius", (b.RadiusKm / 695_700).ToString("0.00##", Inv) + " solar radii"));
                if (b.TemperatureK is { } t) f.Add(new("Surface", t.ToString("#,0", Inv) + " K"));
                if (b.AgeMillionYears is { } age) f.Add(new("Age", age >= 1000 ? (age / 1000).ToString("0.##", Inv) + " billion years" : age.ToString("#,0", Inv) + " million years"));
                if (b.AbsoluteMagnitude is { } mag) f.Add(new("Abs. magnitude", mag.ToString("0.00", Inv)));
            }
            else
            {
                if (b.Gravity is { } g) f.Add(new("Gravity", g.ToString("0.00", Inv) + " g"));
                if (b.TemperatureK is { } t) f.Add(new("Temperature", t.ToString("#,0", Inv) + " K"));
                if (b.PressureAtm is > 0 and var p) f.Add(new("Pressure", p.ToString(p < 0.01 ? "0.0000" : "0.00", Inv) + " atm"));
                f.Add(new("Atmosphere", b.Atmosphere.Length > 0 ? Cap(b.Atmosphere) : "None"));
                if (b.AtmosphereComposition.Count > 0)
                    f.Add(new("Air", string.Join(", ", b.AtmosphereComposition.Take(4).Select(a => $"{a.Name} {a.Percent:0.#}%"))));
                f.Add(new("Volcanism", b.Volcanism.Length > 0 ? Cap(b.Volcanism) : "None"));
                if (b.TerraformState.Length > 0) f.Add(new("Terraforming", b.TerraformState));
                f.Add(new("Landable", b.Landable ? (b.WasFootfalled == false ? "Yes · no footfall yet" : "Yes") : "No"));
                f.Add(new("Mass", b.Mass.ToString(b.Mass < 0.01 ? "0.0000" : "0.00##", Inv) + " Earth masses"));
                f.Add(new("Radius", b.RadiusKm.ToString("#,0", Inv) + " km"));
                if (b.Composition.Count > 0)
                    f.Add(new("Make-up", string.Join(", ", b.Composition.Where(c => c.Percent >= 0.5).Select(c => $"{c.Name} {c.Percent:0}%"))));
                if (b.Materials.Count > 0)
                    f.Add(new("Materials", string.Join(", ", b.Materials.OrderByDescending(m => m.Percent).Take(6).Select(m => $"{Cap(m.Name)} {m.Percent:0.#}%"))));
            }
            if (b.OrbitalPeriodDays is { } op) f.Add(new("Orbit", Days(op)));
            if (b.RotationDays is { } rd) f.Add(new("Day", Days(Math.Abs(rd)) + (b.TidalLock ? " · tidally locked" : "")));
            if (b.Rings.Count > 0)
                f.Add(new(b.Rings.All(r => r.IsBelt) ? "Belts" : "Rings", string.Join(", ", b.Rings.Select(r => r.Class))));
            return f;
        }
    }

    /// <summary>Genera on the body and how far you are with each species you sampled.</summary>
    public IReadOnlyList<Fact> Biology
    {
        get
        {
            var list = new List<Fact>();
            foreach (var o in Body.Organics.Values)
                list.Add(new(o.Species, o.Stage switch { 3 => "Analysed", 2 => "Sampled 2 of 3", 1 => "Sampled 1 of 3", _ => "" }));
            foreach (var g in Body.Genuses.Where(g => !Body.Organics.Values.Any(o => o.Genus.Equals(g, StringComparison.OrdinalIgnoreCase))))
                list.Add(new(g, "Not sampled"));
            return list;
        }
    }

    public bool HasBiology => Biology.Count > 0;

    public string SignalsText => Body.Signals.Count == 0 ? ""
        : string.Join("  ·  ", Body.Signals.Select(s => $"{s.Count} {s.Type.ToLowerInvariant()}"));
    public bool HasSignals => Body.Signals.Count > 0;

    private static string Days(double d) => d switch
    {
        < 1 => (d * 24).ToString("0.#", Inv) + " hours",
        < 1000 => d.ToString("0.#", Inv) + " days",
        _ => (d / 365.25).ToString("0.#", Inv) + " years",
    };

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

public sealed record Fact(string Label, string Value);
