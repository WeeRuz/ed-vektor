using System.Globalization;
using System.Text.Json;
using EdVektor.Journal.Exo;

namespace EdVektor.Journal.Tests;

/// <summary>
/// The EDEXO port against EDEXO's own output (edexo-golden.json, from EDEXO's EDDN test systems, via Elite Nexus):
/// the same species shown, at the same chance.
/// </summary>
public class ExoGoldenTests
{
    private static readonly Lazy<JsonDocument> Golden = new(() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "edexo-golden.json"))));

    private static IEnumerable<JsonElement> Cases => Golden.Value.RootElement.GetProperty("cases").EnumerateArray();

    private static JsonElement G(JsonElement e, string k) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v : default;

    private static double? Num(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : null;
    private static string? Str(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;
    private static bool? Bool(JsonElement e) => e.ValueKind is JsonValueKind.True or JsonValueKind.False ? e.GetBoolean() : null;

    private static IEnumerable<JsonElement> Arr(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : [];

    private static List<(string, double)> Pairs(JsonElement e) =>
        [.. Arr(e).Select(x => (Str(G(x, "Name")) ?? "", Num(G(x, "Percent")) ?? 0))];

    private static List<string> Strings(JsonElement e) => [.. Arr(e).Select(Str).OfType<string>()];

    private static List<(string, int)> Parents(JsonElement e) =>
        [.. Arr(e).Where(p => p.ValueKind == JsonValueKind.Object).Select(p => p.EnumerateObject().First())
            .Select(p => (p.Name, (int)(Num(p.Value) ?? 0)))];

    private static ExoBody Body(JsonElement c)
    {
        var s = G(c, "scan");
        var comp = G(s, "composition");
        return new ExoBody
        {
            PlanetClass = Str(G(s, "PlanetClass")) ?? "",
            AtmosphereType = Str(G(s, "AtmosphereType")),
            Atmosphere = Str(G(s, "Atmosphere")),
            AtmosphereComposition = Pairs(G(s, "atmosphereComposition")),
            Materials = Pairs(G(s, "materials")),
            Composition = comp.ValueKind == JsonValueKind.Object ? [Num(G(comp, "Ice")) ?? 0, Num(G(comp, "Rock")) ?? 0, Num(G(comp, "Metal")) ?? 0] : null,
            GravityMs2 = Num(G(s, "SurfaceGravity")),
            TemperatureK = Num(G(s, "SurfaceTemperature")),
            PressurePa = Num(G(s, "SurfacePressure")),
            Volcanism = Str(G(s, "Volcanism")),
            Landable = Bool(G(s, "Landable")),
            MassEm = Num(G(s, "MassEM")),
            RadiusM = Num(G(s, "radius")),
            SemiMajorAxisM = Num(G(s, "SemiMajorAxis")),
            Eccentricity = Num(G(s, "Eccentricity")),
            InclinationDeg = Num(G(s, "OrbitalInclination")),
            PeriapsisDeg = Num(G(s, "Periapsis")),
            AscendingNodeDeg = Num(G(s, "AscendingNode")),
            MeanAnomalyDeg = Num(G(s, "MeanAnomaly")),
            OrbitalPeriodS = Num(G(s, "OrbitalPeriod")),
            RotationPeriodS = Num(G(s, "RotationPeriod")),
            TidalLock = Bool(G(s, "TidalLock")),
            TerraformState = Str(G(s, "TerraformState")),
            DistanceLs = Num(G(c, "distanceLs")),
            Parents = Parents(G(c, "parents")),
        };
    }

    private static ExoContext Context(JsonElement cs)
    {
        var c = G(cs, "ctx");
        var coords = G(c, "systemCoords");
        return new ExoContext
        {
            HostStarType = Str(G(c, "parentStarType")),
            HostStarSubclass = Num(G(c, "parentStarSubclass")) is { } sc ? (int)sc : null,
            HostStarLuminosity = Str(G(c, "parentStarLuminosity")),
            MainStarClass = Str(G(c, "systemMainStarClass")),
            ColourStarType = Str(G(c, "colourStarType")),
            ColourCandidateStarTypes = Strings(G(c, "colourCandidateStarTypes")),
            OrbitDistanceLs = Num(G(c, "orbitDistanceFromParentStarLs")),
            OrbitsAStar = Bool(G(c, "orbitsAStar")),
            ParentKind = Str(G(c, "parentKind")),
            SystemAddress = Num(G(c, "systemAddress")) is { } sa ? (long)sa : null,
            RegionIndex = Num(G(c, "regionIndex")) is { } ri ? (byte)ri : null,
            SignalHints = Strings(G(c, "signalHints")),
            SystemCoords = coords.ValueKind == JsonValueKind.Object ? [Num(G(coords, "x")) ?? 0, Num(G(coords, "y")) ?? 0, Num(G(coords, "z")) ?? 0] : null,
            HostStarClasses = Strings(G(c, "hostStarClasses")),
            MainStarType = Str(G(c, "systemMainStarType")),
            MainStarLuminosity = Str(G(c, "systemMainStarLuminosity")),
            MainStarIsArrival = Bool(G(c, "systemMainStarIsArrival")) == true,
            SystemStars = [.. Arr(G(c, "systemStars")).Select(s => (Str(G(s, "type")) ?? "", Str(G(s, "luminosity"))))],
            SystemBodyClasses = Strings(G(c, "systemBodyClasses")),
            SystemBodyListComplete = Bool(G(c, "systemBodyListComplete")) == true,
            StellarIrradiance = Num(G(c, "stellarIrradiance")),
            Stars = [.. Arr(G(cs, "stars")).Select(s => new StarInfo
            {
                BodyId = (int)(Num(G(s, "bodyId")) ?? 0),
                StarType = Str(G(s, "starType")) ?? "",
                Luminosity = Str(G(s, "luminosity")),
                Subclass = Num(G(s, "subclass")) is { } sub ? (int)sub : null,
                DistanceLs = Num(G(s, "distanceFromArrivalLs")),
            })],
        };
    }

    private static ExoState State(JsonElement c)
    {
        var state = new ExoState { Signals = Num(G(c, "signals")) is { } n ? (int)n : null };
        foreach (var h in Arr(G(c, "genusHints")))
        {
            if (Str(G(h, "Genus_Localised")) is { } l) state.Genera.Add(l);
            if (Str(G(h, "Genus")) is { } g) state.Genera.Add(g);
        }
        return state;
    }

    private static SystemInfo System(JsonElement c)
    {
        var pos = Arr(G(c, "pos")).Select(p => Num(p) ?? 0).ToArray();
        var sys = new SystemInfo
        {
            Name = Str(G(c, "system")) ?? "",
            Address = Num(G(G(c, "ctx"), "systemAddress")) is { } a ? (long)a : null,
            Coords = pos.Length == 3 ? pos : null,
            AllBodiesFound = Bool(G(c, "allFound")) == true,
        };
        foreach (var r in Arr(G(c, "sysRecs")))
        {
            var id = (long)(Num(G(r, "bodyId")) ?? 0);
            // EDEXO files barycentres under 2,010,000,000 + their id.
            if (id >= 2_010_000_000)
            {
                if (Num(G(r, "semiMajorAxis")) is { } s) sys.Barycentres[(int)(id - 2_010_000_000)] = s;
                continue;
            }
            sys.Records.Add(new SysRecord
            {
                BodyId = (int)id,
                Name = Str(G(r, "bodyName")) ?? "",
                StarType = Str(G(r, "starType")),
                Subclass = Num(G(r, "subclass")) is { } sub ? (int)sub : null,
                Luminosity = Str(G(r, "luminosity")),
                StellarMass = Num(G(r, "stellarMass")),
                RadiusM = Num(G(r, "radius")),
                SurfaceTemperatureK = Num(G(r, "surfaceTemperature")),
                AbsoluteMagnitude = Num(G(r, "absoluteMagnitude")),
                DistanceLs = Num(G(r, "distanceFromArrivalLs")),
                SemiMajorAxisM = Num(G(r, "semiMajorAxis")),
                Parents = Parents(G(r, "parents")),
                PlanetClass = Str(G(r, "planetClass")),
            });
        }
        return sys;
    }

    [Fact]
    public void Matches_edexo_on_its_eddn_test_bodies()
    {
        var db = ExoDb.Instance;
        Assert.True(db.Species.Count > 100, "the EDEXO database did not load");
        var failures = new List<string>();
        var count = 0;
        foreach (var c in Cases)
        {
            count++;
            var got = Exo.Exo.Predict(Body(c), Context(c), State(c));
            var name = Str(G(c, "body")) ?? "?";
            var shown = got.Where(x => !x.Unlikely).Select(x => (Id: db.Species[x.Species].Id, Pct: x.Chance * 100.0)).ToList();
            var want = Arr(G(c, "shown")).Select(p => (Id: Str(p[0]) ?? "", Pct: Num(p[1]))).ToList();
            var a = shown.Select(x => x.Id).Order(StringComparer.Ordinal).ToList();
            var b = want.Select(x => x.Id).Order(StringComparer.Ordinal).ToList();
            if (!a.SequenceEqual(b))
            {
                failures.Add($"{name}: shown [{string.Join(", ", a)}], EDEXO [{string.Join(", ", b)}]");
                continue;
            }
            foreach (var (id, p) in want)
            {
                var mine = shown.First(x => x.Id == id).Pct;
                if (p is { } pv && mine is { } m && Math.Abs(pv - m) > 0.051)
                    failures.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: {id} {m:F1} %, EDEXO {pv:F1} %"));
            }
        }
        Assert.True(count > 10);
        Assert.True(failures.Count == 0, $"{failures.Count} of {count}:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void Builds_edexos_context_from_the_system_and_shows_the_same()
    {
        var db = ExoDb.Instance;
        var failures = new List<string>();
        foreach (var c in Cases)
        {
            var name = Str(G(c, "body")) ?? "?";
            var want = Context(c);
            var got = ExoContextBuilder.Build(db, System(c), (int)(Num(G(c, "bodyId")) ?? 0), want.SignalHints);
            static bool Close(double? a, double? b) => a is { } x && b is { } y ? Math.Abs(x - y) <= 1e-6 * Math.Max(Math.Abs(y), 1.0) : a is null && b is null;
            var checks = new (string What, bool Ok)[]
            {
                ("host star", got.HostStarType == want.HostStarType),
                ("main star", got.MainStarClass == want.MainStarClass),
                ("colour star", got.ColourStarType == want.ColourStarType),
                ("host classes", got.HostStarClasses.SequenceEqual(want.HostStarClasses)),
                ("orbit distance", Close(got.OrbitDistanceLs, want.OrbitDistanceLs)),
                ("starlight", Close(got.StellarIrradiance, want.StellarIrradiance)),
                ("region", got.RegionIndex == want.RegionIndex),
                ("body classes", got.SystemBodyClasses.SequenceEqual(want.SystemBodyClasses)),
            };
            foreach (var (what, ok) in checks)
                if (!ok) failures.Add($"{name}: {what}");
            got.Stars = want.Stars;
            var a = Exo.Exo.Predict(Body(c), got, State(c)).Where(x => !x.Unlikely).Select(x => db.Species[x.Species].Id).Order(StringComparer.Ordinal).ToList();
            var b = Arr(G(c, "shown")).Select(p => Str(p[0])).OfType<string>().Order(StringComparer.Ordinal).ToList();
            if (!a.SequenceEqual(b)) failures.Add($"{name}: shown [{string.Join(", ", a)}], EDEXO [{string.Join(", ", b)}]");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
