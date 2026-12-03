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

using System.Globalization;
using System.Text.Json;
using static EdVektor.Journal.Exo.ExoText;

namespace EdVektor.Journal.Exo;

/// <summary>
/// EDEXO's passes after the floors (genusBodySplit, genusPrior, speciesSplit, conchaOrder, chanceRecalibration):
/// fitted tables that re-split a genus between its species, re-weigh genera by how often bodies like this one carry
/// them, and calibrate the chances.
/// </summary>
public static class ExoPost
{
    private const double GenusPriorWeight = 0.75;
    private const double RegionGenusMinSystems = 100.0;

    private static readonly string[] VolcanismFamilies =
        ["water", "nitrogen", "ammonia", "methane", "carbon dioxide", "silicate", "metallic", "rocky"];

    private static double R1(double x) => Exo.JsRound(x * 10.0) / 10.0;
    private static double? Pct(ExoCandidate c) => c.Chance * 100.0;
    private static void SetPct(ExoCandidate c, double p) => c.Chance = p / 100.0;
    private static bool Finite(double? x) => x is { } v && double.IsFinite(v);
    private static string Inv(long v) => v.ToString(CultureInfo.InvariantCulture);

    // --- JSON access with serde_json's forgiving indexing (missing → nothing) --------------------

    private static JsonElement J(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) ? v : default;

    private static double? N(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : null;
    private static bool IsObj(JsonElement e) => e.ValueKind == JsonValueKind.Object;

    /// <summary>An object's properties in key order (serde_json's map is sorted).</summary>
    private static IEnumerable<JsonProperty> Sorted(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object ? e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal) : [];

    private static IEnumerable<JsonElement> Arr(JsonElement e) =>
        e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : [];

    // --- Facts ------------------------------------------------------------------------------------

    private static string VolcanismFamily(string? raw)
    {
        var s = (raw ?? "").ToLowerInvariant();
        if (!ReportsVolcanism(s)) return "none";
        foreach (var k in VolcanismFamilies)
            if (s.Contains(k, StringComparison.Ordinal)) return k;
        return "other";
    }

    /// <summary>EDEXO atmosphereKey ("CarbonDioxide" → "carbon dioxide", "NeonRich" → "neon-rich").</summary>
    internal static string AtmosphereKey(string? a)
    {
        var s = (a ?? "").Replace("Sulfur", "Sulphur").Replace("sulfur", "sulphur").Trim();
        if (s.Length == 0 || s.Equals("none", StringComparison.OrdinalIgnoreCase) || s.Equals("no atmosphere", StringComparison.OrdinalIgnoreCase))
            return "none";
        if (!s.Any(char.IsWhiteSpace))
        {
            var rich = s.EndsWith("Rich", StringComparison.Ordinal) && s != "Rich";
            var core = rich ? s[..^4] : s;
            var words = new List<string>();
            var cur = new System.Text.StringBuilder();
            var prevLower = false;
            foreach (var ch in core)
            {
                if (char.IsAsciiLetterUpper(ch) && prevLower) { words.Add(cur.ToString()); cur.Clear(); }
                prevLower = char.IsAsciiLetterLower(ch);
                cur.Append(ch);
            }
            words.Add(cur.ToString());
            var o = (string.Join(" ", words.Select(w => w.ToLowerInvariant())) + (rich ? "-rich" : "")).Trim();
            return o.Length == 0 ? "none" : o;
        }
        var outText = string.Join(" ", s.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("thin" or "thick" or "hot")));
        if (outText.EndsWith(" rich", StringComparison.Ordinal)) outText = outText[..^5] + "-rich";
        return outText.Length == 0 ? "none" : outText;
    }

    private static string? BodyType(ExoBody b)
    {
        var cls = b.PlanetClass.Trim().ToLowerInvariant();
        if (cls.Length == 0) return null;
        return cls switch
        {
            "high metal content body" or "high metal content world" => "hmc",
            "rocky body" => "rocky",
            "metal rich body" or "metal-rich body" => "metal-rich",
            "rocky ice body" or "rocky ice world" => "rocky-ice",
            "icy body" => "icy",
            _ => PlanetClassId(cls) ?? cls,
        };
    }

    // --- Which species of a genus (genus-body-split.json) -----------------------------------------

    private static List<double>? GenusBodyShares(ExoDb db, string genusDir, List<string> ids, ExoBody b, byte? region)
    {
        var table = J(J(db.GenusBodySplit, "genera"), genusDir);
        if (!IsObj(table) || ids.Count == 0) return null;
        var regionName = region is { } ri ? db.RegionName(ri) : null;
        var facts = new (string Key, string? Value)[]
        {
            ("type", BodyType(b)),
            ("volc", VolcanismFamily(b.Volcanism)),
            ("temp25", Finite(b.TemperatureK) ? Inv((long)Math.Floor(b.TemperatureK!.Value / 25.0)) : null),
            ("atmo", b.AtmosphereType is { } at ? AtmosphereKey(at) : null),
        };
        string? Fact(string f) => facts.FirstOrDefault(x => x.Key == f).Value;
        var airTellsTemperature = Fact("atmo") is { } am && am != "none";
        var regionalObj = J(table, "regional");
        (double Facts, double Prior)? blend = IsObj(regionalObj) ? (N(J(regionalObj, "facts")) ?? 0, N(J(regionalObj, "prior")) ?? 0) : null;
        string? regionKey = blend is not null && regionName is not null && region is { } r2 && r2 < db.RegionJoin.Count ? db.RegionJoin[r2] : null;
        var regional = ids.Select(id => regionName is not null && region is { } r3 && db.CodexRegion.TryGetValue(r3, out var m)
            && m.TryGetValue(id, out var v) ? v : null).ToList();
        var regionKnown = regional.Any(x => x is not null);
        var regionTotal = regional.Sum(x => x ?? 0);
        var galaxy = ids.Select(id => db.CodexGalaxy.TryGetValue(id, out var v) ? (double?)v : null).ToList();
        var galaxyTotal = galaxy.Sum(x => x ?? 0);
        var useRegion = regionName is not null && regionTotal >= RegionGenusMinSystems;
        var prior = useRegion ? regional : galaxyTotal >= RegionGenusMinSystems ? galaxy : null;
        var priorTotal = useRegion ? regionTotal : galaxyTotal;
        var features = Arr(J(table, "features")).Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList();
        double nIds = ids.Count;
        var logs = new List<double>();
        for (var i = 0; i < ids.Count; i++)
        {
            var row = J(J(table, "species"), ids[i]);
            var lp = 0.0;
            if (IsObj(row))
            {
                var here = regionKey is not null ? J(J(row, "regions"), regionKey) : default;
                var hasHere = here.ValueKind != JsonValueKind.Undefined;
                foreach (var f in features)
                {
                    if (Fact(f) is not { } v) continue;
                    if (f == "temp25" && airTellsTemperature) continue;
                    var count = N(J(J(row, f), v)) ?? 0;
                    var values = N(J(J(table, "valueCounts"), f)) ?? 1;
                    var n = N(J(row, "n")) ?? 0;
                    var galaxyWide = (count + 0.5) / (n + 0.5 * (values + 1.0));
                    if (blend is not { } bl) lp += Math.Log(galaxyWide);
                    else
                    {
                        var own = hasHere ? N(J(J(here, f), v)) ?? 0 : 0;
                        var hn = hasHere ? N(J(here, "n")) ?? 0 : 0;
                        lp += Math.Log((own + bl.Facts * galaxyWide) / (hn + bl.Facts));
                    }
                }
            }
            if (blend is { } bp)
            {
                if (galaxyTotal > 0)
                {
                    var gs = ((galaxy[i] ?? 0) + 0.5) / (galaxyTotal + 0.5 * nIds);
                    lp += regionKnown ? Math.Log(((regional[i] ?? 0) + bp.Prior * gs) / (regionTotal + bp.Prior)) : Math.Log(gs);
                }
            }
            else if (prior is not null)
                lp += Math.Log(((prior[i] ?? 0) + 0.5) / (priorTotal + 0.5 * nIds));
            logs.Add(lp);
        }
        var top = logs.Aggregate(double.NegativeInfinity, Math.Max);
        var w = logs.Select(l => Math.Exp(l - top)).ToList();
        var z = w.Sum();
        return [.. w.Select(x => x / z)];
    }

    public static void ApplyGenusBodySplit(ExoDb db, List<ExoCandidate> c, ExoBody b, ExoContext ctx)
    {
        var genera = J(db.GenusBodySplit, "genera");
        if (!IsObj(genera)) return;
        var groups = new List<(string Genus, List<int> Rows)>();
        for (var k = 0; k < c.Count; k++)
        {
            var d = db.Species[c[k].Species].GenusDir;
            if (c[k].Unlikely || !IsObj(J(genera, d))) continue;
            var gi = groups.FindIndex(g => g.Genus == d);
            if (gi >= 0) groups[gi].Rows.Add(k); else groups.Add((d, [k]));
        }
        foreach (var (genus, rows) in groups)
        {
            if (rows.Count < 2) continue;
            var ids = rows.Select(k => db.Species[c[k].Species].Id).ToList();
            if (GenusBodyShares(db, genus, ids, b, ctx.RegionIndex) is not { } shares) continue;
            var measured = Enumerable.Range(0, rows.Count).Where(j => Finite(Pct(c[rows[j]]))).ToList();
            double? genusPct = measured.Count == 0 ? null : measured.Sum(j => Pct(c[rows[j]]) ?? 0);
            var measuredShare = measured.Sum(j => shares[j]);
            for (var j = 0; j < rows.Count; j++)
            {
                var k = rows[j];
                c[k].GenusShare = R1(shares[j] * 100.0) / 100.0;
                if (genusPct is { } gp && measuredShare > 0 && measured.Contains(j))
                    SetPct(c[k], R1(Math.Min(gp * shares[j] / measuredShare, 100.0)));
            }
            var floor = N(J(J(genera, genus), "floor")) ?? 0;
            if (floor <= 0) continue;
            var best = 0;
            for (var j = 1; j < rows.Count; j++)
                if (shares[j] > shares[best]) best = j;
            for (var j = 0; j < rows.Count; j++)
            {
                var k = rows[j];
                if (j == best || shares[j] >= floor || c[k].Sampled) continue;
                c[k].Unlikely = true;
                c[k].Failed.Add($"Which {db.Species[c[k].Species].Genus}~");
            }
        }
    }

    // --- Genus prior (genus-prior.json) -----------------------------------------------------------

    public static string GenusPriorKey(string name)
    {
        var l = Letters(name);
        return l.Length > 6 ? l[..6] : l;
    }

    private static List<string> GenusPriorCells(ExoBody b, int signals, string? host, bool coarse)
    {
        var ty = BodyType(b) ?? "?";
        var n = Inv(Math.Min(signals, 5));
        var atmo = AtmosphereKey(b.AtmosphereType);
        var temp = Finite(b.TemperatureK) ? Inv((long)Math.Floor(b.TemperatureK!.Value / 20.0)) : "?";
        var star = HostStarClassKey(host) ?? "?";
        var volc = VolcanismFamily(b.Volcanism);
        var cells = new List<string[]>();
        if (!coarse && Finite(b.PressurePa) && Finite(b.GravityMs2) && temp != "?")
        {
            static string Band(double v, double[] edges) => Inv(edges.Count(e => v >= e));
            var pb = Band(b.PressurePa!.Value / Exo.AtmPa, [0.002, 0.005, 0.01, 0.03, 0.1]);
            var gb = Band(b.GravityMs2!.Value / Exo.EarthG, [0.05, 0.1, 0.15, 0.25, 0.4]);
            cells.Add(["P0", ty, n, atmo, temp, pb, gb, star, volc]);
            cells.Add(["P1", ty, n, atmo, temp, pb, gb]);
        }
        cells.Add(["L0", ty, n, atmo, temp, star, volc]);
        cells.Add(["L1", ty, n, atmo, temp, star]);
        cells.Add(["L2", ty, n, atmo, temp]);
        cells.Add(["L3", ty, n, atmo]);
        cells.Add(["L4", ty, n]);
        cells.Add(["L5", n]);
        return [.. cells.Select(x => string.Join("|", x))];
    }

    /// <summary>(cell key, bodies, genus → share).</summary>
    private static (string Key, double N, JsonElement P)? GenusPriorFor(ExoDb db, ExoBody b, int signals, string? host, bool coarse)
    {
        var f = db.GenusPrior;
        var min = N(J(f, "min")) ?? 0;
        foreach (var key in GenusPriorCells(b, signals, host, coarse))
        {
            var cell = J(J(f, "cells"), key);
            if (N(J(cell, "n")) is { } n && n >= min) return (key, n, J(cell, "p"));
        }
        return null;
    }

    private static bool SpatiallyGated(string id)
    {
        id = id.ToLowerInvariant();
        return new[] { "electricae_radialem", "cone", "bark_mound", "brain_tree", "sinuous_tuber", "crystalline_shards" }
            .Any(g => id.Contains(g, StringComparison.Ordinal));
    }

    private static double Share(JsonElement p, string g) => N(J(p, g)) ?? 0;

    public static void ApplyGenusPrior(ExoDb db, List<ExoCandidate> c, ExoBody b, ExoContext ctx, ExoState state)
    {
        if (state.Genera.Count > 0) return;
        if (state.Signals is not { } signals || signals < 1) return;
        if (GenusPriorFor(db, b, signals, ctx.HostStarType, false) is not { } prior) return;
        var (_, n, p) = prior;
        var placed = c.Where(x => SpatiallyGated(db.Species[x.Species].Id)).Select(x => GenusPriorKey(db.Species[x.Species].Genus)).ToList();
        var groups = new List<(string G, List<int> Rows)>();
        for (var k = 0; k < c.Count; k++)
        {
            var x = c[k];
            if (x.Unlikely || !Finite(Pct(x))) continue;
            var g = GenusPriorKey(db.Species[x.Species].Genus);
            if (placed.Contains(g)) continue;
            var gi = groups.FindIndex(y => y.G == g);
            if (gi >= 0) groups[gi].Rows.Add(k); else groups.Add((g, [k]));
        }
        if (groups.Count < 2) return;
        var mass = groups.Select(g => g.Rows.Sum(k => Pct(c[k]) ?? 0)).ToList();
        var total = mass.Sum();
        if (total <= 0) return;
        var floor = 0.5 / n;
        var target = groups.Select((g, j) =>
        {
            var pg = Math.Max(Share(p, g.G), floor);
            return Math.Exp((1.0 - GenusPriorWeight) * Math.Log(Math.Max(mass[j] / 100.0, 1e-6)) + GenusPriorWeight * Math.Log(pg));
        }).ToList();
        var z = target.Sum();
        for (var j = 0; j < groups.Count; j++)
        {
            var after = target[j] / z * total;
            var k = mass[j] > 0 ? after / mass[j] : 0;
            foreach (var r in groups[j].Rows) SetPct(c[r], R1(Math.Min((Pct(c[r]) ?? 0) * k, 100.0)));
        }
    }

    public static void RescueByGenusPrior(ExoDb db, List<ExoCandidate> c, ExoBody b, ExoContext ctx, ExoState state)
    {
        if (state.Genera.Count > 0) return;
        if (state.Signals is not { } signals || signals < 1) return;
        if (GenusPriorFor(db, b, signals, ctx.HostStarType, false) is not { } prior) return;
        var p = prior.P;
        var shown = c.Where(x => !x.Unlikely).Select(x => GenusPriorKey(db.Species[x.Species].Genus)).ToList();
        var order = Enumerable.Range(0, c.Count).OrderByDescending(k => Pct(c[k]) ?? -1.0).ToList();
        foreach (var k in order)
        {
            if (!c[k].Unlikely || c[k].Failed.Count != 1 || c[k].Failed[0] != "Chance here~") continue;
            var g = GenusPriorKey(db.Species[c[k].Species].Genus);
            if (shown.Contains(g) || SpatiallyGated(db.Species[c[k].Species].Id)) continue;
            var pg = Share(p, g);
            if (Pct(c[k]) is not { } pc || !double.IsFinite(pc)) continue;
            if (pg < 0.8) continue;
            var blended = Math.Exp((1.0 - GenusPriorWeight) * Math.Log(Math.Max(pc / 100.0, 1e-6)) + GenusPriorWeight * Math.Log(pg));
            c[k].Unlikely = false;
            c[k].Failed.Clear();
            SetPct(c[k], R1(Math.Min(blended * 100.0, 100.0)));
            shown.Add(g);
        }
    }

    private static bool PrasinumOnThinAmmonia(ExoDb db, ExoCandidate x, ExoBody b, ExoContext ctx) =>
        db.Species[x.Species].Id == "anemone_prasinum_bioluminescent"
        && ctx.MainStarClass is not null
        && !x.GateUnresolved
        && Letters(FoldSpellingLower(ExoMatcher.ScanAtmosphere(b))) == "ammonia"
        && b.PlanetClass.ToLowerInvariant() == "rocky body";

    public static void VetoUnseenGenera(ExoDb db, List<ExoCandidate> c, ExoBody b, ExoContext ctx, ExoState state)
    {
        if (state.Genera.Count > 0) return;
        if (state.Signals is not { } signals || signals < 1) return;
        var host = ctx.HostStarType;
        if (GenusPriorFor(db, b, signals, host, true) is not { } coarsePrior) return;
        var coarse = coarsePrior.P;
        var genera = new List<string>();
        var protectedG = new List<string>();
        foreach (var x in c.Where(x => !x.Unlikely))
        {
            var k = GenusPriorKey(db.Species[x.Species].Genus);
            if (!genera.Contains(k)) genera.Add(k);
            if (SpatiallyGated(db.Species[x.Species].Id) || x.Sampled || PrasinumOnThinAmmonia(db, x, b, ctx)) protectedG.Add(k);
        }
        var limits = J(db.GenusPrior, "veto");
        var fineLimits = J(db.GenusPrior, "vetoFine");
        var fine = IsObj(fineLimits) && fineLimits.EnumerateObject().Any() ? GenusPriorFor(db, b, signals, host, false) : null;
        var fineCell = fine is { } fc && fc.Key.StartsWith('P') ? fine : null;
        bool FineSays(string g) => fineCell is { } cell && N(J(fineLimits, g)) is { } lim && Share(cell.P, g) < lim;
        var vetoed = genera.Where(g => !protectedG.Contains(g) && (Share(coarse, g) < (N(J(limits, g)) ?? 0) || FineSays(g))).ToList();
        if (vetoed.Count == 0) return;
        if (vetoed.Count == genera.Count)
        {
            var keep = 0;
            for (var i = 0; i < vetoed.Count; i++)
                if (Share(coarse, vetoed[i]) > Share(coarse, vetoed[keep])) keep = i;
            vetoed.RemoveAt(keep);
        }
        foreach (var x in c.Where(x => !x.Unlikely))
            if (vetoed.Contains(GenusPriorKey(db.Species[x.Species].Genus)))
            {
                x.Unlikely = true;
                x.Failed.Add("Chance here~");
            }
    }

    // --- Which species, from fitted tables (species-split.json) -----------------------------------

    private static readonly Dictionary<string, string> StarFold = new(StringComparer.Ordinal)
    {
        ["TTS"] = "TTS", ["AeBe"] = "AeBe", ["DA"] = "D", ["DAB"] = "D", ["DAO"] = "D", ["DAZ"] = "D", ["DAV"] = "D", ["DB"] = "D",
        ["DBZ"] = "D", ["DBV"] = "D", ["DO"] = "D", ["DOV"] = "D", ["DQ"] = "D", ["DC"] = "D", ["DCV"] = "D", ["DX"] = "D", ["D"] = "D",
        ["WC"] = "W", ["WN"] = "W", ["WNC"] = "W", ["WO"] = "W", ["W"] = "W", ["CS"] = "C", ["CN"] = "C", ["CJ"] = "C", ["CH"] = "C",
        ["CHd"] = "C", ["C"] = "C", ["MS"] = "MS", ["S"] = "S", ["N"] = "N", ["H"] = "H", ["SupermassiveBlackHole"] = "H", ["X"] = "X",
        ["RoguePlanet"] = "X", ["Nebula"] = "X", ["StellarRemnantNebula"] = "X",
    };

    private static readonly HashSet<string> MainSequence = ["O", "B", "A", "F", "G", "K", "M", "L", "T", "Y"];

    private static string StarClassFold(string t) =>
        StarFold.TryGetValue(t, out var v) ? v : MainSequence.Contains(t) ? t : "other";

    /// <summary>EDEXO lumClass: its pattern tries "I…" first, so II, III and IV read as "I", VI and VII as "V".</summary>
    private static string LumClass(string? l) =>
        l is null ? "?" : l.StartsWith('I') ? "I" : l.StartsWith('V') ? "V" : "other";

    private static (Dictionary<string, string> Cat, Dictionary<string, double> Num) SplitFacts(ExoDb db, ExoBody b, ExoContext ctx, ExoState state)
    {
        var cat = new Dictionary<string, string>(StringComparer.Ordinal);
        var n = new Dictionary<string, double>(StringComparer.Ordinal);
        var pc = b.PlanetClass.ToLowerInvariant();
        cat["cls"] = pc.Length == 0 ? "?" : pc;
        var at = (b.AtmosphereType ?? "").Trim();
        cat["atmo"] = at.Length == 0 || at.Equals("none", StringComparison.OrdinalIgnoreCase) || at.Equals("no atmosphere", StringComparison.OrdinalIgnoreCase)
            ? "none"
            : StripAtmosphereDensity(at).ToLowerInvariant().Replace(" ", "");
        var a = (b.Atmosphere ?? "").ToLowerInvariant();
        cat["dens"] = at.Length == 0 || at.Equals("none", StringComparison.OrdinalIgnoreCase) ? "none"
            : a.Contains("thick", StringComparison.Ordinal) ? "thick"
            : a.Contains("thin", StringComparison.Ordinal) ? "thin" : "other";
        foreach (var g in new[] { "carbondioxide", "sulphurdioxide", "oxygen", "nitrogen", "argon", "neon", "methane", "ammonia", "water", "helium", "hydrogen" })
            n[$"gas_{g}"] = b.AtmosphereComposition.LastOrDefault(x => x.Name.ToLowerInvariant() == g).Percent;
        var v = (b.Volcanism ?? "").ToLowerInvariant();
        var none = v.Trim().Length == 0 || v.Contains("no volcanism", StringComparison.Ordinal);
        cat["volc"] = none ? "none" : VolcanismFamilies.FirstOrDefault(k => v.Contains(k, StringComparison.Ordinal)) ?? "other";
        cat["volclvl"] = none ? "none" : v.Contains("major", StringComparison.Ordinal) ? "major" : v.Contains("minor", StringComparison.Ordinal) ? "minor" : "mid";
        static double Nz(double? x) => x is { } d && double.IsFinite(d) && d != 0 ? d : double.NaN;
        n["temp"] = Nz(b.TemperatureK);
        n["grav_g"] = Nz(b.GravityMs2) / Exo.EarthG;
        n["press_atm"] = Finite(b.PressurePa) ? b.PressurePa!.Value / Exo.AtmPa : double.NaN;
        n["mass"] = Nz(b.MassEm);
        n["radius_km"] = Nz(b.RadiusM / 1000.0);
        n["sma_ls"] = Nz(b.SemiMajorAxisM / Exo.LightSecondM);
        n["dist_ls"] = Nz(b.DistanceLs);
        n["ecc"] = Finite(b.Eccentricity) ? b.Eccentricity!.Value : 0;
        n["orb_d"] = Nz(b.OrbitalPeriodS is { } o ? Math.Abs(o) / 86_400.0 : null);
        n["rot_d"] = Nz(b.RotationPeriodS is { } r ? Math.Abs(r) / 86_400.0 : null);
        cat["tidal"] = b.TidalLock == true ? "1" : "0";
        var comp = b.Composition ?? [0, 0, 0];
        n["c_ice"] = comp[0];
        n["c_rock"] = comp[1];
        n["c_metal"] = comp[2];
        foreach (var m in new[] { "iron", "sulphur", "carbon", "nickel", "phosphorus", "chromium", "germanium", "vanadium", "manganese", "zinc" })
            n[$"mat_{m}"] = b.Materials.LastOrDefault(x => x.Name.ToLowerInvariant() == m).Percent;
        cat["parent"] = b.Parents.Count > 0 ? b.Parents[0].Kind : "none";
        var hostParent = b.Parents.FirstOrDefault(x => x.Kind == "Star");
        var host = hostParent.Kind is null ? null : ctx.Stars.FirstOrDefault(s => s.BodyId == hostParent.Id);
        cat["host"] = host is null ? "?" : StarClassFold(host.StarType);
        cat["hostlum"] = host is null ? "?" : LumClass(host.Luminosity);
        cat["hostsub_c"] = host?.Subclass is { } sub ? Inv(sub) : "-1";
        var main = ctx.Stars.OrderBy(s => s.DistanceLs ?? 0).ThenBy(s => s.BodyId).FirstOrDefault();
        cat["main"] = main is null ? "?" : StarClassFold(main.StarType);
        cat["nstars_c"] = Inv(Math.Min(ctx.Stars.Count, 4));
        if (ctx.SystemCoords is { } c)
        {
            double D(double[] p) => Math.Sqrt(Math.Pow(p[0] - c[0], 2) + Math.Pow(p[1] - c[1], 2) + Math.Pow(p[2] - c[2], 2));
            n["core_ly"] = D(db.Core);
            n["y_abs"] = Math.Abs(c[1]);
            cat["region"] = db.RegionIndex(c[0], c[2]) is { } ri && db.RegionName(ri) is { } rn ? rn : "?";
            n["neb_ly"] = db.Nebulae.Count == 0 ? double.NaN : db.Nebulae.Min(D);
            n["gua_ly"] = db.Guardian.Count == 0 ? double.NaN : db.Guardian.Min(D);
        }
        else
        {
            foreach (var k in new[] { "core_ly", "y_abs", "neb_ly", "gua_ly" }) n[k] = double.NaN;
            cat["region"] = "?";
        }
        cat["bioc"] = Inv(Math.Min(state.Signals ?? 0, 5));
        return (cat, n);
    }

    /// <summary>Re-splits each genus between its species from the fitted table; returns the genera it split.</summary>
    public static List<string> ApplySpeciesSplit(ExoDb db, List<ExoCandidate> c, ExoBody b, ExoContext ctx, ExoState state)
    {
        var f = db.SpeciesSplit;
        var done = new List<string>();
        var genera = J(f, "genera");
        if (!IsObj(genera)) return done;
        (Dictionary<string, string> Cat, Dictionary<string, double> Num)? facts = null;
        foreach (var gp in Sorted(genera))
        {
            var genus = gp.Name;
            var table = gp.Value;
            var rows = Enumerable.Range(0, c.Count)
                .Where(k => !c[k].Unlikely && db.Species[c[k].Species].Genus.Trim().Equals(genus, StringComparison.OrdinalIgnoreCase)).ToList();
            if (rows.Count < 2 || !rows.All(k => IsObj(J(table, db.Species[c[k].Species].Id)))) continue;
            facts ??= SplitFacts(db, b, ctx, state);
            var (cat, num) = facts.Value;
            var cols = new List<string>();
            foreach (var cp in Sorted(J(f, "categories")))
            {
                var v = cat.GetValueOrDefault(cp.Name) ?? "?";
                var listed = Arr(cp.Value).Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == v);
                cols.Add(listed ? $"{cp.Name}={v}" : $"{cp.Name}=other");
            }
            var log10 = Arr(J(f, "log10")).Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).ToHashSet();
            foreach (var ep in Sorted(J(f, "edges")))
            {
                var v = num.TryGetValue(ep.Name, out var nv) ? nv : double.NaN;
                if (log10.Contains(ep.Name) && double.IsFinite(v)) v = Math.Log10(Math.Max(v, 1e-9));
                if (!double.IsFinite(v)) { cols.Add($"{ep.Name}=nan"); continue; }
                var k = Arr(ep.Value).TakeWhile(x => (N(x) ?? double.PositiveInfinity) <= v).Count();
                cols.Add($"{ep.Name}[{k}]");
            }
            var pair = $"{cat["cls"]}|{cat["atmo"]}";
            var z = new List<(string Id, double V)>();
            foreach (var tp in Sorted(table))
            {
                var t = tp.Value;
                if (N(J(t, "prior")) is { } prior) { z.Add((tp.Name, prior)); continue; }
                var s = N(J(t, "b")) ?? 0;
                var w = J(t, "w");
                foreach (var col in cols) s += N(J(w, col)) ?? 0;
                var supported = Arr(J(t, "support")).Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == pair);
                z.Add((tp.Name, supported ? s : -50.0));
            }
            var top = z.Select(x => x.V).Aggregate(double.NegativeInfinity, Math.Max);
            var sum = 0.0;
            for (var i = 0; i < z.Count; i++)
            {
                z[i] = (z[i].Id, Math.Exp(z[i].V - top));
                sum += z[i].V;
            }
            double ShareOf(string id) => z.FirstOrDefault(x => x.Id == id).V / sum;
            var sSum = rows.Sum(k => ShareOf(db.Species[c[k].Species].Id));
            if (sSum <= 0) continue;
            var total = rows.Sum(k => Pct(c[k]) ?? 0);
            foreach (var k in rows)
            {
                var s = ShareOf(db.Species[c[k].Species].Id) / sSum;
                c[k].GenusShare = R1(s * 100.0) / 100.0;
                if (total > 0) SetPct(c[k], R1(total * s));
            }
            done.Add(genus);
        }
        return done;
    }

    /// <summary>Concha labiata leads renibus on low gravity, renibus leads elsewhere.</summary>
    public static void OrderConchaPair(ExoDb db, List<ExoCandidate> c, ExoBody b)
    {
        if (b.GravityMs2 is not { } ms2 || !double.IsFinite(ms2)) return;
        int? Find(string id)
        {
            for (var k = 0; k < c.Count; k++)
                if (!c[k].Unlikely && db.Species[c[k].Species].Id == id) return k;
            return null;
        }
        if (Find("concha_concha_labiata") is not { } lab || Find("concha_concha_renibus") is not { } ren) return;
        for (var k = 0; k < c.Count; k++)
            if (!c[k].Unlikely && db.Species[c[k].Species].GenusDir == "concha" && k != lab && k != ren) return;
        if (c[lab].Chance is not { } lp || c[ren].Chance is not { } rp) return;
        var labiataLeads = ms2 / Exo.EarthG < 0.124;
        if (labiataLeads == (lp >= rp)) return;
        c[lab].Chance = rp;
        c[ren].Chance = lp;
        (c[lab].GenusShare, c[ren].GenusShare) = (c[ren].GenusShare, c[lab].GenusShare);
    }

    /// <summary>The chances before a DSS, mapped to how often rows showing them came true.</summary>
    public static void Recalibrate(ExoDb db, List<ExoCandidate> c, bool afterDss)
    {
        if (afterDss) return;
        var f = db.Recalibration;
        static List<(double X, double Y)> Points(JsonElement v) =>
            [.. Arr(v).Where(p => p.ValueKind == JsonValueKind.Array && p.GetArrayLength() >= 2
                    && p[0].ValueKind == JsonValueKind.Number && p[1].ValueKind == JsonValueKind.Number)
                .Select(p => (p[0].GetDouble(), p[1].GetDouble()))];
        var pooled = Points(J(f, "pooled"));
        if (pooled.Count == 0) return;
        foreach (var x in c)
        {
            if (Pct(x) is not { } p || !double.IsFinite(p)) continue;
            if (x.Unlikely || p >= 99.5) continue;
            var g = Points(J(J(f, "genera"), db.Species[x.Species].Genus.Trim().ToLowerInvariant()));
            var m = g.Count == 0 ? pooled : g;
            var v = R1(Math.Clamp(Along(m, p / 100.0) * 100.0, 1.0, 99.5));
            if (v != p) SetPct(x, v);
        }
    }

    private static double Along(List<(double X, double Y)> m, double x)
    {
        var first = m[0];
        var last = m[^1];
        if (x <= first.X) return first.X > 0 ? first.Y * x / first.X : first.Y;
        if (x >= last.X) return last.Y + (x - last.X) * (1.0 - last.Y) / Math.Max(1.0 - last.X, 1e-9);
        for (var i = 1; i < m.Count; i++)
        {
            var (x0, y0) = m[i - 1];
            var (x1, y1) = m[i];
            if (x <= x1) return y0 + (y1 - y0) * (x - x0) / Math.Max(x1 - x0, 1e-9);
        }
        return last.Y;
    }
}
