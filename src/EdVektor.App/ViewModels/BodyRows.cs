using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Controls;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>A page that shows the system strip (Exploration, Body).</summary>
public interface ISystemStrip
{
    ObservableCollection<StripColumn> Strip { get; }

    /// <summary>The same bodies for the rows view: a row per star.</summary>
    ObservableCollection<StripRow> StripRows { get; }

    /// <summary>Rings down the rows view's stars, for stars that circle each other.</summary>
    IReadOnlyList<RowRing> RowRings { get; }

    /// <summary>The body picked.</summary>
    BodyRowViewModel? Selected { get; }

    /// <summary>The same bodies seen from above.</summary>
    Orrery Orrery { get; }

    /// <summary>Which of them is shown.</summary>
    SystemViewOption View { get; }

    string UnscannedText { get; }
    bool HasUnscanned { get; }
}

/// <summary>Builds the rows and strip columns of a system, for any page that shows its bodies.</summary>
public static class SystemBodies
{
    /// <summary>Bodies in the order of the system map: each star, its planets, each planet followed by its moons.</summary>
    public static List<BodyRowViewModel> Rows(SystemScan sys, Action<BodyRowViewModel> select, Action<BodyRowViewModel>? openBody = null)
    {
        var rows = BodyOrder.Of(sys).Select(o => new BodyRowViewModel(o.Body, o.Designation, sys, o.Depth, select, openBody)).ToList();
        // Twins: planets or moons that circle each other (the same barycentre right above them). Not the barycentre
        // of several stars: planets around "AB" circle the stars, not each other.
        var stellar = rows.Where(r => r.Body.IsStar).SelectMany(r => r.Body.Parents).Where(p => p.Kind == "Null")
            .Select(p => p.Id).ToHashSet();
        foreach (var pair in rows.Where(r => !r.Body.IsStar && r.Body.Parents.Count > 0 && r.Body.Parents[0].Kind == "Null"
                         && !stellar.Contains(r.Body.Parents[0].Id))
                     .GroupBy(r => r.Body.Parents[0].Id).Where(g => g.Count() > 1))
            foreach (var row in pair)
                row.Twins = pair.Where(o => o != row).Select(o => o.ShortName).ToList();
        return rows;
    }

    /// <summary>
    /// The strip: a column for every star, and for every planet with its moons below it. A gap before each star, and
    /// before planets that circle several stars ("AB 1").
    /// </summary>
    public static IEnumerable<StripColumn> Columns(IEnumerable<BodyRowViewModel> all)
    {
        var cols = BuildColumns(all).ToList();
        var rings = new RingBuilder(cols);
        // Stars that circle each other: a ring from the first to the last of them, taller for three.
        foreach (var (members, height) in StarGroups(cols.Select(c => c.IsStar ? c.Top : null).ToList()))
            rings.Ring(members.Min(), members.Max(), height);
        rings.Twins();
        return rings.Apply();
    }

    /// <summary>
    /// The rows view: a row for every star with its planets, and a row for the planets that circle several stars
    /// ("AB 1"). The rings tell which rows' stars circle each other.
    /// </summary>
    public static (List<StripRow> Rows, List<RowRing> Rings) StarRows(IEnumerable<BodyRowViewModel> all)
    {
        var rows = new List<StripRow>();
        BodyRowViewModel? star = null;
        string? key = null;
        var planets = new List<StripColumn>();
        void Flush()
        {
            if (star is null && planets.Count == 0) return;
            var rings = new RingBuilder(planets);
            rings.Twins();
            rows.Add(new StripRow(star, star is null ? key ?? "" : "", rings.Apply()));
            star = null;
            planets = [];
        }
        foreach (var col in BuildColumns(all))
        {
            var d = col.Top.Designation;
            if (col.IsStar)
            {
                Flush();
                star = col.Top;
                key = d.Stars;
                continue;
            }
            // Planets of a group of stars ("AB 1") get their own row, named after the stars.
            if (d.Parsed && d.Stars != key && (star is not null || planets.Count > 0)) Flush();
            key = d.Parsed ? d.Stars : key;
            planets.Add(col with { StartsGroup = false });
        }
        Flush();

        var ringList = StarGroups(rows.Select(r => r.Star).ToList())
            .Select(g => new RowRing(g.Members.Min(), g.Members.Max(), g.Height)).ToList();
        return (rows, ringList);
    }

    /// <summary>
    /// Stars that circle each other (share a barycentre), as indexes into the list, with how tall their ring is:
    /// taller for three. Bigger groups (the whole of a large system) are left out, a ring would only cover everything.
    /// </summary>
    private static IEnumerable<(List<int> Members, double Height)> StarGroups(IReadOnlyList<BodyRowViewModel?> items)
    {
        var stars = items.Select((r, i) => (r, i)).Where(t => t.r is { Body.IsStar: true }).Select(t => (Row: t.r!, t.i)).ToList();
        var barycentres = stars.SelectMany(t => t.Row.Body.Parents).Where(p => p.Kind == "Null").Select(p => p.Id).Distinct();
        foreach (var id in barycentres)
        {
            var members = stars.Where(t => t.Row.Body.Parents.Any(p => p.Kind == "Null" && p.Id == id)).Select(t => t.i).ToList();
            if (members.Count is 2 or 3) yield return (members, members.Count == 2 ? 0.43 : 0.49);
        }
    }

    /// <summary>Lays orbit rings across a run of strip columns.</summary>
    private sealed class RingBuilder
    {
        private readonly List<StripColumn> _cols;
        private readonly double[] _left;
        private readonly List<RingSlice>[] _rings;

        public RingBuilder(List<StripColumn> cols)
        {
            _cols = cols;
            _left = new double[cols.Count];
            _rings = cols.Select(_ => new List<RingSlice>()).ToArray();
            // Where each column sits, so a ring can run across several of them.
            var x = 0.0;
            for (var i = 0; i < cols.Count; i++)
            {
                x += cols[i].StartsGroup ? StripColumn.GroupGap : 0;
                _left[i] = x;
                x += StripColumn.Width;
            }
        }

        public void Ring(int from, int to, double height)
        {
            var start = _left[from] + StripColumn.Width / 2;
            var width = _left[to] + StripColumn.Width / 2 - start;
            for (var i = from; i <= to; i++) _rings[i].Add(new RingSlice(start - _left[i], width, height, i == from || i == to));
        }

        /// <summary>Binary planets side by side.</summary>
        public void Twins()
        {
            for (var i = 0; i + 1 < _cols.Count; i++)
            {
                var (a, b) = (_cols[i].Top, _cols[i + 1].Top);
                if (_cols[i].IsStar || _cols[i + 1].IsStar || a.Twins.Count != 1 || b.Twins.Count != 1) continue;
                if (a.Twins[0] == b.ShortName && b.Twins[0] == a.ShortName) Ring(i, i + 1, 0.36);
            }
        }

        public List<StripColumn> Apply() =>
            _cols.Select((c, i) => _rings[i].Count > 0 ? c with { Rings = _rings[i] } : c).ToList();
    }

    private static IEnumerable<StripColumn> BuildColumns(IEnumerable<BodyRowViewModel> all)
    {
        var rows = all.ToList();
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

}

/// <summary>A row of the rows view: a star and its planets, or the planets of a group of stars.</summary>
/// <param name="Star">The star; null for a row of planets that circle several stars.</param>
/// <param name="Label">For such a row, the stars it circles ("AB").</param>
public sealed record StripRow(BodyRowViewModel? Star, string Label, IReadOnlyList<StripColumn> Planets)
{
    public bool HasStar => Star is not null;

    /// <summary>The star as a strip column, so the row's first slot is drawn like the strip.</summary>
    public StripColumn? StarColumn { get; } = Star is null ? null : new StripColumn(Star, [], true, false);
}

/// <summary>An orbit ring down the stars of the rows view, from one row's star to another's.</summary>
public sealed record RowRing(int From, int To, double Width);

/// <summary>A column of the system strip: a star, or a planet with its moons under it.</summary>
/// <param name="StartsGroup">Leaves a gap before it (a new star, or the first planets after the stars).</param>
public sealed record StripColumn(BodyRowViewModel Top, IReadOnlyList<BodyRowViewModel> Moons, bool IsStar, bool StartsGroup)
{
    public bool HasMoons => Moons.Count > 0;

    /// <summary>A column's width in the strip, and the gap before a new star.</summary>
    public const double Width = 104, GroupGap = 22;

    /// <summary>The orbit rings this column draws behind its body: binary planets, and stars circling each other.</summary>
    public IReadOnlyList<RingSlice> Rings { get; init; } = [];

    /// <summary>The gap before this column, which a ring passing through has to cross too.</summary>
    public double GapBefore => StartsGroup ? GroupGap : 0;
}

/// <summary>One body: a row in the list, a disc in the strip and, when selected, the details.</summary>
public sealed class BodyRowViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private bool _isSelected;

    public BodyRowViewModel(ScannedBody body, Designation designation, SystemScan sys, int depth,
        Action<BodyRowViewModel> select, Action<BodyRowViewModel>? openBody = null)
    {
        Body = body;
        Designation = designation;
        Depth = depth;
        // Stars go by their name in the game: the system's name, with A, B, C… when there are several.
        // Planets and moons by what follows it, as the game's system map shows them (AB 1, A 2 a).
        // A word joiner after each hyphen keeps "LM-N" and "d7-12" whole when a long name wraps onto two lines.
        ShortName = body.IsStar || body.Name.Equals(sys.Name, StringComparison.OrdinalIgnoreCase) ? body.Name.Replace("-", "-\u2060")
            : body.Name.StartsWith(sys.Name + " ", StringComparison.OrdinalIgnoreCase) ? body.Name[(sys.Name.Length + 1)..]
            : body.Name;
        IsHighValue = body.IsScanned && body.IsPlanet && body.TotalValue >= SystemViewOption.HighValueAt;
        Look = BodyLook.For(body) with { HighValue = IsHighValue };
        SelectCommand = new RelayCommand(() => select(this));
        OpenBodyCommand = new RelayCommand(() => openBody?.Invoke(this));
        CanOpenBody = openBody is not null;
    }

    public ScannedBody Body { get; }
    public Designation Designation { get; }
    public int Depth { get; }
    public string ShortName { get; }
    public string FullName => Body.Name;
    public BodyLook Look { get; }
    public RelayCommand SelectCommand { get; }

    /// <summary>The bodies it circles with around a shared barycentre (binary planets or moons).</summary>
    public IReadOnlyList<string> Twins { get; internal set; } = [];
    public bool IsTwin => Twins.Count > 0;
    public string TwinTip => IsTwin ? "Circles with " + string.Join(", ", Twins) + " around a shared point (a binary pair)" : "";

    /// <summary>Opens the Body page with this body.</summary>
    public RelayCommand OpenBodyCommand { get; }
    public bool CanOpenBody { get; }

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>Indent in the list for moons.</summary>
    public Avalonia.Thickness Indent => new(Math.Min(Depth, 4) * 14, 0, 0, 0);
    public bool IsChild => Depth > 0;

    /// <summary>A moon of a moon: shown with an arrow down and to the right.</summary>
    public bool IsSubMoon => Depth > 2;

    /// <summary>Indent in the strip, for a moon of a moon.</summary>
    public Avalonia.Thickness MoonIndent => new(Math.Max(0, Depth - 3) * 10, 0, 0, 0);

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

    /// <summary>Worth at least the high value threshold in all (Settings): a gold ring, a gold name, HIGH-VALUE.</summary>
    public bool IsHighValue { get; }

    /// <summary>Everything the body is worth: the scan, mapping it, and its exobiology.</summary>
    public string TotalText => Body.IsScanned ? Format.CreditsShort(Body.TotalValue) : "";

    public string TotalTip
    {
        get
        {
            var b = Body;
            var lines = new List<string> { $"Scan: {Format.Credits(b.Value)}" };
            if (b.MappedValue is { } mv)
                lines.Add(b.Mapped ? "Mapped: included above" : $"Mapping adds: {Format.Credits(Math.Max(0, mv - b.Value))}");
            if (b.BioValue > 0) lines.Add($"Exobiology sampled: {Format.Credits(b.BioValue)}{(b.WasFootfalled == false ? " (x5 first footfall)" : "")}");
            if (b.BioEstimate > 0) lines.Add($"Exobiology not sampled yet: ≈ {Format.Credits(b.BioEstimate)}");
            else if (b.BioSignals > 0 && b.Organics.Count < b.BioSignals) lines.Add("Species not sampled yet are not counted yet");
            lines.Add($"In all: ≈ {Format.Credits(b.TotalValue)}");
            if (IsHighValue) lines.Add($"High value (at least {Format.CreditsShort(SystemViewOption.HighValueAt)})");
            return string.Join("\n", lines);
        }
    }

    /// <summary>A star you can fuel scoop.</summary>
    public bool IsScoopable => Body.IsScoopable;

    /// <summary>Puts the strip's scoop drop just above the star (its disc is centred 46 px down).</summary>
    public Avalonia.Thickness ScoopMargin => new(0, Math.Max(0, 46 - StripDiameter * 0.62 - 17), 0, 0);

    public bool IsWorthMapping => !Body.Mapped && Body.MappedValue >= CurrentSystemViewModel.WorthMapping;
    public bool IsMapped => Body.Mapped;
    public bool IsFirstDiscovery => Body.FirstDiscovery;
    public bool IsFirstMapped => Body.Mapped && Body.FirstMapping;
    public bool IsTerraformable => Body.Terraformable;
    public bool IsLandable => Body.Landable;
    public bool IsFirstFootfall => Body.Landable && Body.WasFootfalled == false;
    public bool HasBio => Body.BioSignals > 0;
    public bool HasGeo => Body.GeoSignals > 0;

    /// <summary>A planet nobody has mapped yet, you included.</summary>
    public bool IsUnmapped => Body.IsPlanet && Body.IsScanned && !Body.WasMapped && !Body.Mapped;

    /// <summary>Signals other than biological ones (geological, human, Thargoid, Guardian, other).</summary>
    public bool HasOtherSignals => Body.Signals.Any(s => s.Type != "Biological" && s.Count > 0);

    /// <summary>Signals other than biological and geological, as short chips.</summary>
    public IReadOnlyList<string> RareSignals => Body.Signals
        .Where(s => s.Type is not ("Biological" or "Geological") && s.Count > 0)
        .Select(s => $"{s.Type.ToUpperInvariant()} {s.Count}").ToList();

    public string OtherSignalsTip => string.Join(", ", Body.Signals.Where(s => s.Type != "Biological" && s.Count > 0)
        .Select(s => $"{s.Count} {s.Type.ToLowerInvariant()}"));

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
            if (b.BioValue > 0) f.Add(new("Exobiology", "≈ " + Format.Credits(b.BioValue) + (b.WasFootfalled == false ? " · first footfall x5" : "")));
            if (b.IsPlanet) f.Add(new("Worth in all", "≈ " + Format.Credits(b.TotalValue) + (IsHighValue ? " · high value" : "")));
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
            if (IsTwin) f.Add(new("Binary with", string.Join(", ", Twins)));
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
