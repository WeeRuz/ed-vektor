// =====================================================================================================================
//  EXOBIOLOGY PREDICTION: PORTED FROM EDEXO BY BAHUCKEL (by way of Elite Nexus's port)
//  EDEXO: https://github.com/bahuckel/EDEXO
//
//  Required Notice: Copyright (c) 2026 bahuckel (https://bahuckel.com/projects/edexo-compare)
//
//  Code: PolyForm Noncommercial License 1.0.0 with EDEXO's additional permissions (licenses/EDEXO-LICENSE.txt).
//  Data (edexo-db.json): CC BY-NC-SA 3.0, partly derived from EDAstro (CMDR Orvidius) (licenses/EDEXO-DATA-LICENSE.txt);
//  region map MIT (c) 2020 Ben Peddell. Non-commercial use only. See THIRD-PARTY-NOTICES.md.
//  Used in ED Vektor with permission granted by bahuckel on 2026-11-30.
// =====================================================================================================================

using System.Text.Json;

namespace EdVektor.Journal.Exo;

public readonly record struct ExoRange(double? Min, double? Max)
{
    public bool HasAny => Min is not null || Max is not null;
}

public sealed record GasBand(string Gas, double? Min, double? Max);

public sealed record OrbitRange(double? Min, double? Max, List<(double FromLs, double Factor)> SoftBelow);

/// <summary>A species' codex conditions, the fields the matcher reads.</summary>
public sealed class Criteria
{
    public List<string> PlanetClassAnyOf { get; init; } = [];
    public List<string> AtmosphereTypeAnyOf { get; init; } = [];
    public string? AtmospherePressureCategory { get; init; }
    public ExoRange? SurfaceGravity { get; init; }
    public ExoRange? SurfaceTemperatureK { get; init; }
    public ExoRange? SurfacePressure { get; init; }
    public List<string> VolcanismIncludes { get; init; } = [];
    public bool VolcanismActiveRequired { get; init; }
    public List<string> AtmosphereTypeRequiredAnyOf { get; init; } = [];
    public List<GasBand> AtmosphereGasSharePct { get; init; } = [];
    public List<Criteria> PresenceAnyOf { get; init; } = [];
    public OrbitRange? OrbitDistanceFromParentStarLs { get; init; }
    public double? SoftMaxSemiMajorAxisLs { get; init; }
    public double? LinkedMaxTempK { get; init; }
    public double? LinkedMinTempK { get; init; }
    public List<string> LinkedAtmosphereAnyOf { get; init; } = [];
    public List<(string Atmosphere, double Max)> MaxPressureByAtmosphere { get; init; } = [];
    public ExoRange? DistanceFromArrivalLs { get; init; }
    public List<string> GeologicalSignalIncludes { get; init; } = [];
    public List<string> VolcanicOnlyAtmospheres { get; init; } = [];
    public List<long> SystemAddressAnyOf { get; init; } = [];
    public bool OutsideSignalCount { get; init; }
    public bool OffListAtmosphereNeedsVolcanism { get; init; }
    public bool SoftNoVolcanism { get; init; }
    public List<string> SystemBodyClassesAnyOf { get; init; } = [];
    public bool? Landable { get; init; }
    public bool AllConditionsRequired { get; init; }
}

public sealed class ExoSpecies
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Genus { get; init; } = "";
    public string GenusDir { get; init; } = "";
    public long? Price { get; init; }
    public int? MinSampleM { get; init; }
    public Criteria Criteria { get; init; } = new();
    /// <summary>(min, max, count) of the profile's surface temperatures.</summary>
    public (double Min, double Max, int Count)? ObservedTemperatureK { get; init; }
    public string? TemperatureCeilingSharedWith { get; init; }
    public List<string> StarColourNull { get; init; } = [];
    public bool DssOnly { get; init; }
    /// <summary>"star" or "material": what decides the colour.</summary>
    public string? ColourSource { get; init; }
    public List<(string Key, string Colour)> ColourMap { get; init; } = [];

    public bool IsBacterium =>
        GenusDir.Trim().Equals("bacterium", StringComparison.OrdinalIgnoreCase) || Genus.Trim().Equals("bacterium", StringComparison.OrdinalIgnoreCase);
}

public sealed record DisplayHistogram(double Min, double Max, List<double> Counts);

public readonly record struct Numeric(double? Min, double? Max, double? Mean, double? Count);

/// <summary>One species' observed habitat.</summary>
public sealed class Profile
{
    public double Samples { get; init; }
    public List<(string Path, List<double> Counts)> Hist { get; } = [];
    public List<(string Path, List<(string Label, double Count)> Counts)> Cat { get; } = [];
    public Dictionary<string, DisplayHistogram> Disp { get; } = [];
    public Dictionary<string, Numeric> Num { get; } = [];
    public double? HostDeterminism { get; init; }

    public List<(string Label, double Count)>? CatOf(string path)
    {
        foreach (var (p, v) in Cat) if (p == path) return v;
        return null;
    }

    public List<double>? HistOf(string path)
    {
        foreach (var (p, v) in Hist) if (p == path) return v;
        return null;
    }
}

public sealed class RegionRow
{
    public string Name { get; init; } = "";
    public double BioSystems { get; init; }
    public Dictionary<string, double> Species { get; init; } = [];
    public double Median { get; init; }
}

public sealed record ExclusionCondition(string Value, string Op, double? IsNum, string? IsStr);

public sealed record EddnRange(double MinK, double MaxK, double Bodies, (double Min, double Max, double Bodies)? Linked);

/// <summary>(expected, species bodies, seen) under one colour star class.</summary>
public readonly record struct NeverUnder(double Expected, double SpeciesBodies, double? Seen);

/// <summary>One measured exclusion.</summary>
public sealed record Exclusion(List<ExclusionCondition> When, double SpeciesBodies, double Expected, double? Seen);

/// <summary>A species' starlight range (Earth units).</summary>
public readonly record struct StarlightRange(bool Gates, double Lo, double Hi, double? OwnLoss, double? BeyondT);

/// <summary>EDEXO's prediction data (edexo-db.json, embedded). Parsed once, on first use.</summary>
public sealed class ExoDb
{
    public string Source { get; private set; } = "";
    public List<ExoSpecies> Species { get; } = [];
    public Dictionary<string, int> ById { get; } = [];
    public Dictionary<string, Profile> Profiles { get; } = [];
    public int Bins { get; private set; }
    public Dictionary<string, List<double>> Edges { get; } = [];
    public double PrevalenceBodies { get; private set; }
    public Dictionary<string, double> Prevalence { get; } = [];
    public List<double> BodyTypeTEdges { get; private set; } = [];
    /// <summary>Backoff levels, finest first: cell key → (species, bodies).</summary>
    public List<Dictionary<string, List<(string Species, double Bodies)>>> BodyTypeLevels { get; } = [];
    public HashSet<string>? RegionSpeciesIds { get; private set; }
    public Dictionary<int, RegionRow> Regions { get; } = [];
    public List<string?> RegionNames { get; private set; } = [];
    public List<List<(int Run, int Region)>> RegionRows { get; private set; } = [];
    public Dictionary<string, Dictionary<string, double>> HostSeen { get; } = [];
    public Dictionary<string, Dictionary<string, NeverUnder>> ColourStarNever { get; } = [];
    public Dictionary<string, (double? Lo, double? Hi, double Bodies)> FirmEdges { get; } = [];
    public Dictionary<string, double> EnvelopeFactor { get; } = [];
    public Dictionary<string, EddnRange> EddnRanges { get; } = [];
    public Dictionary<string, List<Exclusion>> Exclusions { get; } = [];
    public List<double[]> Nebulae { get; private set; } = [];
    public List<double[]> Guardian { get; private set; } = [];
    public List<double[]> Planetary { get; private set; } = [];
    public List<double[]> Radialem { get; private set; } = [];
    public double[] Core { get; private set; } = [25.21875, -20.90625, 25899.96875];
    public Dictionary<string, StarlightRange> Starlight { get; } = [];
    public Dictionary<string, double> GalaxySpecies { get; } = [];
    public Dictionary<string, double> GalaxyGenus { get; } = [];
    public double GalaxyBioSystems { get; private set; }
    public Dictionary<int, Dictionary<string, double>> RegionGenus { get; } = [];
    /// <summary>EDEXO's fitted tables, read as they are.</summary>
    public JsonElement GenusPrior { get; private set; }
    public JsonElement SpeciesSplit { get; private set; }
    public JsonElement Recalibration { get; private set; }
    public JsonElement GenusBodySplit { get; private set; }
    public List<string?> RegionJoin { get; private set; } = [];
    public Dictionary<string, double> CodexGalaxy { get; } = [];
    public Dictionary<int, Dictionary<string, double?>> CodexRegion { get; } = [];
    public Dictionary<string, string> Rarity { get; } = [];
    public Dictionary<int, Dictionary<string, string>> RegionRarity { get; } = [];
    public Dictionary<int, Dictionary<string, (string Presence, double Count)>> RegionTier { get; private set; } = [];
    public Dictionary<int, Dictionary<string, (string Presence, double Count)>> RegionShare { get; private set; } = [];

    private static ExoDb? _instance;
    private static readonly object Gate = new();

    /// <summary>The embedded database (parsed on first use); empty if it is missing or broken.</summary>
    public static ExoDb Instance
    {
        get
        {
            if (_instance is { } db) return db;
            lock (Gate)
            {
                if (_instance is not null) return _instance;
                try
                {
                    using var s = typeof(ExoDb).Assembly.GetManifestResourceStream("EdVektor.Journal.Exo.edexo-db.json");
                    _instance = s is null ? new ExoDb() : Parse(s);
                }
                catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or FormatException)
                {
                    Console.Error.WriteLine("Could not read the exobiology data: " + ex.Message);
                    _instance = new ExoDb();
                }
                return _instance;
            }
        }
    }

    // ---- JSON helpers ----------------------------------------------------------------------------

    private static double? F(JsonElement v) =>
        v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;

    private static double? NumOr(JsonElement v) => v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static JsonElement G(JsonElement o, string key) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(key, out var v) ? v : default;

    private static JsonElement I(JsonElement a, int i) =>
        a.ValueKind == JsonValueKind.Array && i < a.GetArrayLength() ? a[i] : default;

    private static string? S(JsonElement v) => v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool True(JsonElement v) => v.ValueKind == JsonValueKind.True;

    private static bool? Bool(JsonElement v) => v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };

    /// <summary>An object's properties in sorted key order (as the Rust port's maps iterate).</summary>
    private static IEnumerable<JsonProperty> Props(JsonElement o) =>
        o.ValueKind == JsonValueKind.Object ? o.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal) : [];

    private static IEnumerable<JsonElement> Items(JsonElement a) =>
        a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static List<string> Strs(JsonElement v) => [.. Items(v).Select(x => S(x) ?? "")];

    private static List<double> Counts(JsonElement v) => [.. Items(v).Select(x => NumOr(x) ?? 0.0)];

    private static ExoRange? Range(JsonElement v) =>
        v.ValueKind == JsonValueKind.Object ? new ExoRange(F(G(v, "min")), F(G(v, "max"))) : null;

    private static Criteria ParseCriteria(JsonElement v) => new()
    {
        PlanetClassAnyOf = Strs(G(v, "planetClassAnyOf")),
        AtmosphereTypeAnyOf = Strs(G(v, "atmosphereTypeAnyOf")),
        AtmospherePressureCategory = S(G(v, "atmospherePressureCategory")),
        SurfaceGravity = Range(G(v, "surfaceGravity")),
        SurfaceTemperatureK = Range(G(v, "surfaceTemperatureK")),
        SurfacePressure = Range(G(v, "surfacePressure")),
        VolcanismIncludes = Strs(G(v, "volcanismIncludes")),
        VolcanismActiveRequired = True(G(v, "volcanismActiveRequired")),
        AtmosphereTypeRequiredAnyOf = Strs(G(v, "atmosphereTypeRequiredAnyOf")),
        AtmosphereGasSharePct = [.. Items(G(v, "atmosphereGasSharePct")).Select(x => new GasBand(S(G(x, "gas")) ?? "", F(G(x, "min")), F(G(x, "max"))))],
        PresenceAnyOf = [.. Items(G(v, "presenceAnyOf")).Select(ParseCriteria)],
        OrbitDistanceFromParentStarLs = G(v, "orbitDistanceFromParentStarLs") is { ValueKind: JsonValueKind.Object } o
            ? new OrbitRange(F(G(o, "min")), F(G(o, "max")),
                [.. Items(G(o, "softBelow")).Where(s => F(G(s, "fromLs")) is not null && F(G(s, "factor")) is not null)
                    .Select(s => (F(G(s, "fromLs"))!.Value, F(G(s, "factor"))!.Value))])
            : null,
        SoftMaxSemiMajorAxisLs = F(G(v, "softMaxSemiMajorAxisLs")),
        LinkedMaxTempK = F(G(v, "whenAtmosphereLinkedMaxTempK")),
        LinkedMinTempK = F(G(v, "whenAtmosphereLinkedMinTempK")),
        LinkedAtmosphereAnyOf = Strs(G(v, "whenAtmosphereLinkedAtmosphereAnyOf")),
        MaxPressureByAtmosphere = [.. Props(G(v, "maxPressureByAtmosphere")).Where(p => F(p.Value) is not null).Select(p => (p.Name, F(p.Value)!.Value))],
        DistanceFromArrivalLs = Range(G(v, "distanceFromArrivalLs")),
        GeologicalSignalIncludes = Strs(G(v, "geologicalSignalIncludes")),
        VolcanicOnlyAtmospheres = Strs(G(v, "volcanicOnlyAtmospheres")),
        SystemAddressAnyOf = [.. Items(G(v, "systemAddressAnyOf")).Where(x => x.ValueKind == JsonValueKind.Number).Select(x => (long)x.GetDouble())],
        OutsideSignalCount = True(G(v, "outsideSignalCount")),
        OffListAtmosphereNeedsVolcanism = True(G(v, "offListAtmosphereNeedsVolcanism")),
        SoftNoVolcanism = True(G(v, "softNoVolcanism")),
        SystemBodyClassesAnyOf = Strs(G(v, "systemBodyClassesAnyOf")),
        Landable = Bool(G(v, "landable")),
        AllConditionsRequired = True(G(v, "allConditionsRequired")),
    };

    private static Dictionary<int, Dictionary<string, (string, double)>> Verdicts(JsonElement v)
    {
        var o = new Dictionary<int, Dictionary<string, (string, double)>>();
        foreach (var p in Props(v))
        {
            if (!byte.TryParse(p.Name, out var i)) continue;
            o[i] = Props(p.Value).ToDictionary(x => x.Name, x => (S(I(x.Value, 0)) ?? "", NumOr(I(x.Value, 1)) ?? 0.0));
        }
        return o;
    }

    private static List<double[]> Points(JsonElement v) =>
        [.. Items(v).Where(p => NumOr(I(p, 0)) is not null && NumOr(I(p, 1)) is not null && NumOr(I(p, 2)) is not null)
            .Select(p => new[] { I(p, 0).GetDouble(), I(p, 1).GetDouble(), I(p, 2).GetDouble() })];

    public static ExoDb Parse(Stream json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement.Clone();
        var db = new ExoDb { Source = S(G(root, "source")) ?? "" };
        foreach (var s in Items(G(root, "species")))
        {
            var ot = G(s, "observedTemperatureK");
            (double, double, int)? observed = ot.ValueKind == JsonValueKind.Object && F(G(ot, "min")) is { } omin && F(G(ot, "max")) is { } omax
                ? (omin, omax, (int)(NumOr(G(ot, "count")) ?? 0)) : null;
            var rule = G(s, "colourRule");
            var id = S(G(s, "id")) ?? "";
            db.ById[id] = db.Species.Count;
            db.Species.Add(new ExoSpecies
            {
                Id = id,
                Name = S(G(s, "name")) ?? "",
                Genus = S(G(s, "genus")) ?? "",
                GenusDir = S(G(s, "genusDir")) ?? "",
                Price = NumOr(G(s, "price")) is { } pr ? (long)pr : null,
                MinSampleM = NumOr(G(s, "minSampleM")) is { } m ? (int)m : null,
                Criteria = ParseCriteria(G(s, "criteria")),
                ObservedTemperatureK = observed,
                TemperatureCeilingSharedWith = S(G(s, "temperatureCeilingSharedWith")),
                StarColourNull = Strs(G(s, "starColourNull")),
                DssOnly = True(G(s, "dssOnly")),
                ColourSource = rule.ValueKind == JsonValueKind.Object ? S(G(rule, "source")) : null,
                ColourMap = rule.ValueKind == JsonValueKind.Object
                    ? [.. Props(G(rule, "map")).Where(p => S(p.Value) is not null).Select(p => (p.Name, S(p.Value)!))]
                    : [],
            });
        }
        foreach (var p in Props(G(root, "profiles")))
        {
            var v = p.Value;
            var prof = new Profile { Samples = NumOr(G(v, "n")) ?? 0, HostDeterminism = F(G(v, "hostDet")) };
            foreach (var h in Props(G(v, "hist"))) prof.Hist.Add((h.Name, Counts(h.Value)));
            foreach (var c in Props(G(v, "cat")))
                prof.Cat.Add((c.Name, [.. Props(c.Value).Select(x => (x.Name, NumOr(x.Value) ?? 0.0))]));
            foreach (var d in Props(G(v, "disp")))
                if (F(G(d.Value, "min")) is { } min && F(G(d.Value, "max")) is { } max)
                    prof.Disp[d.Name] = new DisplayHistogram(min, max, Counts(G(d.Value, "counts")));
            foreach (var n in Props(G(v, "num")))
                prof.Num[n.Name] = new Numeric(F(G(n.Value, "min")), F(G(n.Value, "max")), F(G(n.Value, "mean")), F(G(n.Value, "count")));
            db.Profiles[p.Name] = prof;
        }
        var edges = G(root, "edges");
        db.Bins = (int)(NumOr(G(edges, "bins")) ?? 16);
        foreach (var e in Props(G(edges, "edges"))) db.Edges[e.Name] = Counts(e.Value);
        var prevalence = G(root, "prevalence");
        db.PrevalenceBodies = NumOr(G(prevalence, "bodies")) ?? 0;
        foreach (var p in Props(G(prevalence, "species"))) db.Prevalence[p.Name] = NumOr(p.Value) ?? 0;
        var btp = G(root, "bodyTypePrior");
        db.BodyTypeTEdges = Counts(G(btp, "tEdges"));
        if (db.BodyTypeTEdges.Count == 0) db.BodyTypeTEdges = [100.0, 160.0, 185.0, 300.0];
        foreach (var level in Items(G(btp, "levels")))
            db.BodyTypeLevels.Add(Props(level).ToDictionary(k => k.Name, k => Props(k.Value).Select(x => (x.Name, NumOr(x.Value) ?? 0.0)).ToList()));
        var rs = G(root, "regionSpecies");
        if (G(rs, "speciesIds") is { ValueKind: JsonValueKind.Array } ids)
            db.RegionSpeciesIds = [.. Items(ids).Select(S).OfType<string>()];
        foreach (var r in Props(G(rs, "regions")))
        {
            if (!byte.TryParse(r.Name, out var i)) continue;
            var species = Props(G(r.Value, "species")).ToDictionary(x => x.Name, x => NumOr(x.Value) ?? 0.0);
            var positive = species.Values.Where(n => double.IsFinite(n) && n > 0).Order().ToList();
            var median = positive.Count > 0 ? positive[positive.Count / 2] : 0.0;
            db.Regions[i] = new RegionRow { Name = S(G(r.Value, "name")) ?? "", BioSystems = NumOr(G(r.Value, "bioSystems")) ?? 0, Species = species, Median = median };
        }
        var regionMap = G(root, "regionMap");
        db.RegionNames = [.. Items(G(regionMap, "regions")).Select(S)];
        db.RegionRows = [.. Items(G(regionMap, "rows")).Select(r => Items(r).Select(p => ((int)(NumOr(I(p, 0)) ?? 0), (int)(NumOr(I(p, 1)) ?? 0))).ToList())];
        foreach (var p in Props(G(root, "hostSeen")))
            db.HostSeen[p.Name] = Props(p.Value).ToDictionary(x => x.Name, x => NumOr(x.Value) ?? 0.0);
        foreach (var p in Props(G(root, "colourStarNever")))
        {
            var m = new Dictionary<string, NeverUnder>();
            foreach (var c in Props(p.Value))
                if (F(G(c.Value, "expected")) is { } e && F(G(c.Value, "speciesBodies")) is { } b)
                    m[c.Name] = new NeverUnder(e, b, F(G(c.Value, "seen")) is { } seen && seen > 0 ? seen : null);
            if (m.Count > 0) db.ColourStarNever[p.Name] = m;
        }
        foreach (var p in Props(G(root, "firmEdges")))
        {
            var (lo, hi) = (F(G(p.Value, "minK")), F(G(p.Value, "maxK")));
            if (lo is not null || hi is not null) db.FirmEdges[p.Name] = (lo, hi, NumOr(G(p.Value, "bodies")) ?? 0);
        }
        foreach (var p in Props(G(root, "envelopeFactor")))
            if (F(G(p.Value, "factor")) is { } x) db.EnvelopeFactor[p.Name] = x;
        foreach (var p in Props(G(root, "eddnRange")))
        {
            var v = p.Value;
            if (F(G(v, "minK")) is { } lo && F(G(v, "maxK")) is { } hi && F(G(v, "bodies")) is { } n)
            {
                (double, double, double)? linked = F(G(v, "linkedMinK")) is { } a && F(G(v, "linkedMaxK")) is { } b2
                    ? (a, b2, F(G(v, "linkedBodies")) ?? n) : null;
                db.EddnRanges[p.Name] = new EddnRange(lo, hi, n, linked);
            }
        }
        foreach (var p in Props(G(root, "exclusions")))
        {
            var list = new List<Exclusion>();
            foreach (var r in Items(p.Value))
            {
                var when = Items(G(r, "when")).Select(c => new ExclusionCondition(S(G(c, "value")) ?? "", S(G(c, "op")) ?? "",
                    NumOr(G(c, "is")), S(G(c, "is")))).ToList();
                if (when.Count > 0) list.Add(new Exclusion(when, NumOr(G(r, "speciesBodies")) ?? 0, NumOr(G(r, "expected")) ?? 0, F(G(r, "seen"))));
            }
            if (list.Count > 0) db.Exclusions[p.Name] = list;
        }
        var sp = G(root, "spatial");
        db.Nebulae = Points(G(sp, "nebulae"));
        db.Guardian = Points(G(sp, "guardian"));
        db.Planetary = Points(G(sp, "planetary"));
        db.Radialem = Points(G(sp, "radialem"));
        var core = G(sp, "core");
        db.Core = [NumOr(I(core, 0)) ?? 25.21875, NumOr(I(core, 1)) ?? -20.90625, NumOr(I(core, 2)) ?? 25899.96875];
        foreach (var p in Props(G(root, "starlight")))
            if (F(G(p.Value, "lo")) is { } lo && F(G(p.Value, "hi")) is { } hi && hi > lo)
                db.Starlight[p.Name] = new StarlightRange(True(G(p.Value, "gate")), lo, hi, F(G(p.Value, "ownLoss")), F(G(p.Value, "beyondT")));
        foreach (var (idx, row) in db.Regions.OrderBy(x => x.Key))
        {
            if (double.IsFinite(row.BioSystems) && row.BioSystems > 0) db.GalaxyBioSystems += row.BioSystems;
            var per = new Dictionary<string, double>();
            foreach (var (id, n) in row.Species.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (!double.IsFinite(n) || n <= 0) continue;
                var gk = GenusKey(id);
                db.GalaxySpecies[id] = db.GalaxySpecies.GetValueOrDefault(id) + n;
                db.GalaxyGenus[gk] = db.GalaxyGenus.GetValueOrDefault(gk) + n;
                per[gk] = per.GetValueOrDefault(gk) + n;
            }
            db.RegionGenus[idx] = per;
        }
        db.GenusPrior = G(root, "genusPrior");
        db.SpeciesSplit = G(root, "speciesSplit");
        db.Recalibration = G(root, "recalibration");
        db.GenusBodySplit = G(root, "genusBodySplit");
        db.RegionJoin = [.. Items(G(root, "regionJoin")).Select(S)];
        foreach (var p in Props(G(root, "codexGalaxy")))
            if (NumOr(p.Value) is { } n) db.CodexGalaxy[p.Name] = n;
        foreach (var p in Props(G(root, "codexRegion")))
            if (byte.TryParse(p.Name, out var i) && p.Value.ValueKind == JsonValueKind.Object)
                db.CodexRegion[i] = Props(p.Value).ToDictionary(x => x.Name, x => NumOr(x.Value));
        foreach (var p in Props(G(root, "rarity")))
            if (S(p.Value) is { } t) db.Rarity[p.Name] = t;
        foreach (var p in Props(G(root, "regionRarity")))
            if (byte.TryParse(p.Name, out var i) && p.Value.ValueKind == JsonValueKind.Object)
                db.RegionRarity[i] = Props(p.Value).Where(x => S(x.Value) is not null).ToDictionary(x => x.Name, x => S(x.Value)!);
        db.RegionTier = Verdicts(G(root, "regionTier"));
        db.RegionShare = Verdicts(G(root, "regionShare"));
        return db;
    }

    /// <summary>"stratum_stratum_tectonicas" → "stratum_stratum".</summary>
    public static string GenusKey(string id) => id.LastIndexOf('_') is var i and >= 0 ? id[..i] : "";

    public Profile? ProfileOf(string id) => Profiles.GetValueOrDefault(id);

    /// <summary>klightspeed region index for galactic x/z (null outside the map).</summary>
    public byte? RegionIndex(double x, double z)
    {
        var px = Math.Floor((x + 49985.0) * 83.0 / 4096.0);
        var pz = Math.Floor((z + 24105.0) * 83.0 / 4096.0);
        if (px is < 0 or >= 2048 || pz is < 0 or >= 2048) return null;
        if ((int)pz >= RegionRows.Count) return null;
        var rx = 0.0;
        foreach (var (run, region) in RegionRows[(int)pz])
        {
            if (px < rx + run) return region > 0 ? (byte)region : null;
            rx += run;
        }
        return null;
    }

    /// <summary>EDEXO's rarity tier: the region's where it grows there, else the galaxy-wide one.</summary>
    public string? RarityOf(string id, byte? region) =>
        region is { } r && RegionRarity.TryGetValue(r, out var m) && m.TryGetValue(id, out var t) ? t : Rarity.GetValueOrDefault(id);

    public string? RegionName(byte index) => index < RegionNames.Count ? RegionNames[index] : null;
}
