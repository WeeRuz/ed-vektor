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

using static EdVektor.Journal.Exo.ExoText;

namespace EdVektor.Journal.Exo;

/// <summary>
/// EDEXO's demotion passes (demotionPasses.ts): rules that need the whole system (its position, its stars, its other
/// bodies, its region) and run over the matcher's rows.
/// </summary>
public static class ExoDemote
{
    private const double RegionGenusShareMin = 0.0025;
    private const double RegionGenusMinRecords = 200.0;
    private const double RegionSiblingDepletion = 0.05;
    private const double RegionSiblingDepletionMaxShare = 0.05;
    private const double RegionDepletionMaxRatio = 0.05;
    private const double RegionDepletionMinExpected = 200.0;

    private enum SpatialKind { Nebula, Guardian, Core }

    private sealed record SpatialGate(SpatialKind Kind, double Threshold, (double Band, double Factor)? SoftBand, bool Beyond,
        double? RadialemWithin = null, double? PlanetaryWithin = null);

    private static SpatialGate? SpatialGateOf(string id0)
    {
        var id = id0.ToLowerInvariant();
        if (id.Contains("electricae_radialem")) return new(SpatialKind.Nebula, 150.0, (200.0, 0.1), false, 50.0, 110.0);
        if (id.Contains("cone") || id.Contains("bark_mound")) return new(SpatialKind.Nebula, 150.0, (300.0, 0.5), false);
        if (id.Contains("brain_tree")) return new(SpatialKind.Guardian, 700.0, (1000.0, 0.5), false);
        if (id.Contains("sinuous_tuber")) return new(SpatialKind.Core, 21000.0, null, false);
        if (id.Contains("crystalline_shards")) return new(SpatialKind.Core, 19500.0, null, true);
        return null;
    }

    private static double Dist(double[] a, double[] b) =>
        Math.Sqrt(Math.Pow(a[0] - b[0], 2) + Math.Pow(a[1] - b[1], 2) + Math.Pow(a[2] - b[2], 2));

    private static double? Nearest(double[] from, List<double[]> pts) => pts.Count == 0 ? null : pts.Min(p => Dist(from, p));

    /// <summary>(passes, soft factor when in the soft band); null = no gate, or nothing to judge it by.</summary>
    private static (bool Passes, double? Band)? EvaluateSpatial(ExoDb db, string id, double[] at)
    {
        if (SpatialGateOf(id) is not { } gate) return null;
        if (gate.Kind == SpatialKind.Core)
        {
            var d = Dist(at, db.Core);
            return (gate.Beyond ? d >= gate.Threshold : d <= gate.Threshold, null);
        }
        if (Nearest(at, gate.Kind == SpatialKind.Nebula ? db.Nebulae : db.Guardian) is not { } near) return null;
        var passes = near <= gate.Threshold;
        if (!passes && gate.PlanetaryWithin is { } w && Nearest(at, db.Planetary) is { } dp && dp <= w) passes = true;
        if (!passes && gate.RadialemWithin is { } w2 && db.Radialem.Count > 0 && Nearest(at, db.Radialem) is { } dr && dr <= w2) passes = true;
        double? band = gate.SoftBand is { } sb && !passes && near > gate.Threshold && near <= sb.Band ? sb.Factor : null;
        return (passes, band);
    }

    private sealed record HostGate(string[] Allowed, bool Main, bool OrHost, bool AnyStar, bool Firm, (string Class, string[] Lum)[] Luminosity);

    private static readonly string[] AllLum = ["I", "II", "III", "IV", "V", "VI", "VII"];

    private static HostGate? HostGateOf(string id0)
    {
        var id = id0.ToLowerInvariant();
        (string, string[])[] bDwarf = [("B", ["IV", "V"])];
        (string, string[])[] bGiant = [("B", ["I", "II", "III"])];
        (string, string[])[] bSubAGiant = [("B", ["VI"]), ("A", ["I", "II", "III"]), ("AeBe", [])];
        (string, string[])[] rubeum = [("B", ["IV", "VI"]), ("A", ["I", "II", "III"]), ("AeBe", [])];
        (string, string[])[] oStar = [("A", []), ("AeBe", AllLum)];
        if (id.Contains("amphora")) return new(["A", "B"], true, true, true, false, []);
        if (id.Contains("anemone_luteolum") || id.Contains("anemone_blatteum_bioluminescent")) return new(["B"], true, false, true, true, bDwarf);
        if (id.Contains("anemone_roseum")) return new(["B"], true, false, true, true, bGiant);
        if (id.Contains("anemone_croceum")) return new(["B", "A"], true, false, true, true, bSubAGiant);
        if (id.Contains("anemone_rubeum_bioluminescent")) return new(["B", "A"], true, false, true, true, rubeum);
        if (id.Contains("anemone_puniceum")) return new(["O", "W"], true, false, true, true, []);
        if (id.Contains("anemone_prasinum_bioluminescent")) return new(["O", "W", "A"], true, false, true, true, oStar);
        if (id.Contains("stratum_araneamus")) return new(["A", "N", "B", "H"], true, false, true, false, []);
        if (id.Contains("stratum_tectonicas")) return new(["O", "B", "F", "K", "M", "L", "T", "Y", "TTS", "D", "W", "H", "other"], false, false, false, false, []);
        if (id.Contains("concha_labiata")) return new(["O", "B", "A", "F", "G", "K", "L", "T", "Y", "TTS", "D", "W", "N", "H", "other"], true, true, false, false, []);
        if (id.Contains("crystalline_shards")) return new(["A", "F", "G", "K", "M", "L", "T", "Y", "TTS", "other"], false, false, false, false, []);
        if (id.Contains("electricae_pluma")) return new(["A", "N", "D", "H"], true, true, true, false, []);
        return null;
    }

    private static string? Yerkes(string? v0)
    {
        var v = (v0 ?? "").Trim().ToUpperInvariant();
        if (v == "0") return "I";
        return new[] { "VII", "VI", "V", "IV", "III", "II", "I" }.FirstOrDefault(c => v.StartsWith(c, StringComparison.Ordinal));
    }

    /// <summary>The luminosity rule's verdict; null when it does not apply or cannot be read.</summary>
    private static bool? LuminosityVerdict(HostGate g, string? ty0, string? lum)
    {
        if (ty0?.Trim() is not { Length: > 0 } ty) return null;
        if (g.Luminosity.Length == 0) return null;
        var herbig = ty.Equals("aebe", StringComparison.OrdinalIgnoreCase) || ty.ToLowerInvariant().Contains("herbig");
        var cls = HostStarClassKey(ty);
        (string Class, string[] Lum)? rule = null;
        if (herbig)
        {
            foreach (var x in g.Luminosity) if (x.Class == "AeBe") { rule = x; break; }
            if (rule is null) foreach (var x in g.Luminosity) if (x.Class == "A") { rule = x; break; }
        }
        else if (cls is not null)
            foreach (var x in g.Luminosity) if (x.Class == cls) { rule = x; break; }
        if (rule is not { } r) return null;
        if (r.Lum.Length == 0) return false;
        if (Yerkes(lum) is not { } y) return null;
        return r.Lum.Contains(y);
    }

    /// <summary>null = no gate or nothing to judge it on.</summary>
    private static bool? EvaluateHostGate(string id, ExoContext ctx)
    {
        if (HostGateOf(id) is not { } g) return null;
        if (g.Main)
        {
            if (ctx.MainStarClass is not { } main) return null;
            var classPasses = g.Allowed.Contains(main);
            var lum = classPasses ? LuminosityVerdict(g, ctx.MainStarType, ctx.MainStarLuminosity) : null;
            var hostPasses = g.OrHost && ctx.HostStarClasses.Any(c => g.Allowed.Contains(c));
            var anyStar = g.AnyStar && ctx.SystemStars.Any(s =>
                HostStarClassKey(s.StarType) is { } c && g.Allowed.Contains(c) && (LuminosityVerdict(g, s.StarType, s.Luminosity) ?? true));
            return classPasses && (lum ?? true) || hostPasses || anyStar;
        }
        if (ctx.HostStarClasses.Count == 0) return null;
        return ctx.HostStarClasses.Any(c => g.Allowed.Contains(c));
    }

    private enum BodyGate { None, Pass, Fail, Unresolved }

    private static string BodyKey(string s) => new(s.Trim().ToLowerInvariant().Where(c => !char.IsWhiteSpace(c) && c != '_' && c != '-').ToArray());

    private static string[] Synonyms(string e) => e.Trim().ToLowerInvariant() switch
    {
        "earth-like world" or "earthlike world" => ["earthlikebody", "earthlikeworld"],
        "ammoniac world" or "ammonia world" => ["ammoniaworld", "ammoniacworld"],
        "water giant" => ["watergiant"],
        "water world" => ["waterworld"],
        "gas giant with water-based life" => ["gasgiantwithwaterbasedlife"],
        "gas giant with ammonia-based life" => ["gasgiantwithammoniabasedlife"],
        _ => [],
    };

    private static BodyGate EvaluateSystemBodyGate(List<string> wanted, ExoContext ctx)
    {
        if (wanted.Count == 0) return BodyGate.None;
        if (ctx.SystemBodyClasses.Count == 0) return BodyGate.Unresolved;
        var present = ctx.SystemBodyClasses.Select(BodyKey).Where(k => k.Length > 0).ToHashSet();
        foreach (var e in wanted)
            if (present.Contains(BodyKey(e)) || Synonyms(e).Any(present.Contains)) return BodyGate.Pass;
        return ctx.SystemBodyListComplete ? BodyGate.Fail : BodyGate.Unresolved;
    }

    private static void Demote(List<MatchRow> strict, List<MatchRow> unlikely, int i, string field)
    {
        var m = strict[i];
        strict.RemoveAt(i);
        m.Unlikely = true;
        m.Failed.Add(field + "~");
        unlikely.Add(m);
    }

    /// <summary>((rare by genus share, share)?, enrichment) of a species in a region.</summary>
    private static ((bool Rare, double Share)?, double?) RegionalGenus(ExoDb db, byte region, string id)
    {
        if (!db.Regions.TryGetValue(region, out var row)) return (null, null);
        if (!(db.RegionSpeciesIds?.Contains(id) ?? false)) return (null, null);
        var gk = ExoDb.GenusKey(id);
        var records = db.RegionGenus.TryGetValue(region, out var m) ? m.GetValueOrDefault(gk) : 0.0;
        if (records == 0) return (null, null);
        var n = row.Species.TryGetValue(id, out var nn) && double.IsFinite(nn) && nn > 0 ? nn : 0.0;
        var share = n / records;
        var rare = records >= RegionGenusMinRecords && share < RegionGenusShareMin;
        double? enrichment = null;
        if (records >= RegionGenusMinRecords)
        {
            var g = db.GalaxyGenus.GetValueOrDefault(gk);
            var s = db.GalaxySpecies.GetValueOrDefault(id);
            if (g != 0 && s != 0) enrichment = share / (s / g);
        }
        return ((rare, share), enrichment);
    }

    public static string FieldOf(string f) => f.TrimEnd('~', '!');

    private static MatchRow Copy(MatchRow r) => new()
    {
        Species = r.Species, Unlikely = r.Unlikely, PresenceFactor = r.PresenceFactor, Failed = [.. r.Failed],
        GateUnresolved = r.GateUnresolved, Restored = r.Restored,
    };

    /// <param name="dssGenera">The genus folders the DSS named; null without a DSS.</param>
    /// <param name="hintKeys">The keys <see cref="ExoMatcher.GenusNamed"/> tests species against.</param>
    public static void RunDemotionPasses(ExoDb db, ExoBody b, ExoContext ctx, ExoState state, List<MatchRow> strict, List<MatchRow> unlikely,
        List<string>? dssGenera, HashSet<string> hintKeys)
    {
        string Id(MatchRow r) => db.Species[r.Species].Id;

        // Spatial gates: a nebula, a Guardian site, the galactic core.
        if (ctx.SystemCoords is not { } at)
        {
            foreach (var m in strict)
                if (SpatialGateOf(db.Species[m.Species].Id) is not null) m.GateUnresolved = true;
        }
        else
        {
            for (var i = strict.Count - 1; i >= 0; i--)
            {
                if (EvaluateSpatial(db, Id(strict[i]), at) is not { } ev) continue;
                if (ev.Passes) continue;
                if (ev.Band is { } f)
                {
                    strict[i].PresenceFactor = (strict[i].PresenceFactor ?? 1.0) * f;
                    continue;
                }
                Demote(strict, unlikely, i, "Spatial");
            }
        }

        // Host star gates.
        if (ctx.HostStarClasses.Count == 0 && ctx.MainStarClass is null)
        {
            foreach (var m in strict)
                if (HostGateOf(db.Species[m.Species].Id) is not null) m.GateUnresolved = true;
        }
        else
        {
            for (var i = strict.Count - 1; i >= 0; i--)
                if (EvaluateHostGate(Id(strict[i]), ctx) == false) Demote(strict, unlikely, i, "StarType");
            foreach (var m in unlikely)
            {
                if (m.Failed.Any(f => FieldOf(f) == "StarType")) continue;
                if (EvaluateHostGate(db.Species[m.Species].Id, ctx) == false) m.Failed.Add("StarType~");
            }
        }

        // Bodies the system must hold.
        for (var i = strict.Count - 1; i >= 0; i--)
        {
            switch (EvaluateSystemBodyGate(db.Species[strict[i].Species].Criteria.SystemBodyClassesAnyOf, ctx))
            {
                case BodyGate.Unresolved: strict[i].GateUnresolved = true; break;
                case BodyGate.Fail: Demote(strict, unlikely, i, "System bodies"); break;
            }
        }

        // Starlight outside what the species has been seen under: kept at a lower chance.
        if (ctx.StellarIrradiance is { } light && double.IsFinite(light))
            foreach (var m in strict)
            {
                if (!db.Starlight.TryGetValue(db.Species[m.Species].Id, out var sl)) continue;
                if (!sl.Gates || light >= sl.Lo && light <= sl.Hi) continue;
                var factor = sl.OwnLoss is { } o && sl.BeyondT is { } s && s > 0 ? Math.Clamp(o / s, 0.05, 1.0) : 0.05;
                m.PresenceFactor = (m.PresenceFactor ?? 1.0) * factor;
            }

        if (ctx.RegionIndex is { } region)
        {
            // Regionally rare siblings.
            var groups = new List<(string Genus, List<int> Rows)>();
            for (var i = 0; i < strict.Count; i++)
            {
                var g = db.Species[strict[i].Species].GenusDir;
                var e = groups.FindIndex(x => x.Genus == g);
                if (e >= 0) groups[e].Rows.Add(i);
                else groups.Add((g, [i]));
            }
            bool SpecificAtm(MatchRow r)
            {
                var l = db.Species[r.Species].Criteria.AtmosphereTypeAnyOf;
                return l.Count > 0 && !l.Any(v => v.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)) && !AllowlistMeansAnyThin(l);
            }
            var down = new List<int>();
            foreach (var (_, idxs) in groups)
            {
                if (idxs.Count < 2) continue;
                var judged = idxs.Select(i =>
                {
                    var (v, e) = RegionalGenus(db, region, Id(strict[i]));
                    return (Row: i, Verdict: v, Enrich: e);
                }).ToList();
                int? top = null;
                for (var k = 0; k < judged.Count; k++)
                    if (judged[k].Enrich is { } e && (top is not { } t || judged[t].Enrich is not { } te || e > te)) top = k;
                var specificCount = idxs.Count(j => SpecificAtm(strict[j]));
                bool Keyed(int i)
                {
                    var sp = db.Species[strict[i].Species];
                    return sp.Criteria.VolcanismIncludes.Count > 0 && VolcanismMatchesFragments(b.Volcanism, sp.Criteria.VolcanismIncludes)
                        || SpecificAtm(strict[i]) && specificCount == 1;
                }
                var topE = top is { } tt ? judged[tt].Enrich : null;
                var rare = judged.Select((x, k) => (x, k)).Where(p =>
                        p.x.Verdict is { Rare: true } && !Keyed(p.x.Row)
                        || p.k != top && p.x.Enrich is not null
                           && topE is { } te2 && te2 > 0 && (p.x.Enrich ?? 0) / te2 < RegionSiblingDepletion
                           && (p.x.Verdict?.Share ?? 0.0) < RegionSiblingDepletionMaxShare)
                    .Select(p => p.x.Row).ToList();
                if (rare.Count == 0 || rare.Count == idxs.Count) continue;
                down.AddRange(rare);
            }
            down.Sort((a, c) => c.CompareTo(a));
            foreach (var i in down) Demote(strict, unlikely, i, "Region");

            // Regionally depleted.
            if (db.Regions.TryGetValue(region, out var row))
                for (var i = strict.Count - 1; i >= 0; i--)
                {
                    var sid = Id(strict[i]);
                    if (!(db.RegionSpeciesIds?.Contains(sid) ?? false) || row.BioSystems <= 0) continue;
                    var total = db.GalaxySpecies.GetValueOrDefault(sid);
                    if (total == 0 || db.GalaxyBioSystems == 0) continue;
                    var expected = total / db.GalaxyBioSystems * row.BioSystems;
                    var count = row.Species.GetValueOrDefault(sid);
                    var ratio = expected > 0 ? count / expected : 1.0;
                    if (expected >= RegionDepletionMinExpected && ratio < RegionDepletionMaxRatio) Demote(strict, unlikely, i, "Region");
                }
        }

        // Recepta deltahedronix on a one-signal icy body.
        if (state.Signals == 1 && b.PlanetClass.Trim().Equals("icy body", StringComparison.OrdinalIgnoreCase))
            for (var i = strict.Count - 1; i >= 0; i--)
                if (Id(strict[i]).Contains("deltahedronix")) Demote(strict, unlikely, i, "BioSignals");

        // Species that need every condition proven (Crystalline Shards) leave unless a DSS names them.
        bool DssNamed(MatchRow r) => dssGenera is not null && ExoMatcher.GenusNamed(db.Species[r.Species], hintKeys);
        bool Proven(MatchRow r)
        {
            var sp = db.Species[r.Species];
            if (sp.Criteria.SystemBodyClassesAnyOf.Count > 0 && EvaluateSystemBodyGate(sp.Criteria.SystemBodyClassesAnyOf, ctx) != BodyGate.Pass) return false;
            if (HostGateOf(sp.Id) is not null && EvaluateHostGate(sp.Id, ctx) != true) return false;
            return true;
        }
        bool AllRequired(MatchRow r) => db.Species[r.Species].Criteria.AllConditionsRequired;
        strict.RemoveAll(r => AllRequired(r) && !DssNamed(r) && !Proven(r));
        unlikely.RemoveAll(r => AllRequired(r) && !DssNamed(r));

        // Put back what the game says must be there.
        List<string> GeneraOf(List<MatchRow> rows)
        {
            var g = new List<string>();
            foreach (var r in rows)
            {
                var d = db.Species[r.Species].GenusDir;
                if (!g.Contains(d)) g.Add(d);
            }
            return g;
        }
        if (dssGenera is not null)
        {
            var shown = GeneraOf(strict);
            var missing = dssGenera.Where(g => !shown.Contains(g)).ToList();
            if (missing.Count > 0)
            {
                static double AtmObj(MatchRow r) => r.Failed.Sum(f => FieldOf(f) switch
                {
                    "PlanetClass" => 1.0,
                    "AtmosphereType" => 1.0,
                    "AtmosphereGas" => 0.5,
                    _ => 0.0,
                });
                static int Obj(MatchRow r) => r.Failed.Count(f => FieldOf(f) != "ObservedTemperature");
                var restored = new List<int>();
                foreach (var g in missing)
                {
                    var cands = Enumerable.Range(0, unlikely.Count).Where(i => db.Species[unlikely[i].Species].GenusDir == g)
                        .OrderBy(i => AtmObj(unlikely[i])).ThenBy(i => Obj(unlikely[i])).ThenBy(i => unlikely[i].Failed.Count).ToList();
                    if (cands.Count > 0)
                    {
                        var best = cands[0];
                        var r = Copy(unlikely[best]);
                        r.Unlikely = false;
                        r.Failed.Clear();
                        strict.Add(r);
                        restored.Add(best);
                    }
                }
                RemoveIndexes(unlikely, restored);
            }
        }
        if (state.Signals is not { } sig || sig <= 0) return;
        var signals = sig;
        if (GeneraOf(strict).Count >= signals) return;
        bool Solely(MatchRow r, string field) => r.Failed.Count > 0 && r.Failed.All(f => FieldOf(f) == field);
        var eligible = Enumerable.Range(0, unlikely.Count).Where(i => Solely(unlikely[i], "ObservedTemperature")).ToList();
        var firmHolds = ctx.MainStarIsArrival;
        double Det(int i) => db.ProfileOf(db.Species[unlikely[i].Species].Id)?.HostDeterminism ?? 0.0;
        var byStar = Enumerable.Range(0, unlikely.Count)
            .Where(i => Solely(unlikely[i], "StarType") && !(firmHolds && HostGateOf(db.Species[unlikely[i].Species].Id) is { Firm: true }))
            .OrderBy(Det).ToList();
        eligible.AddRange(byStar);
        var back = new List<int>();
        foreach (var i in eligible)
        {
            if (GeneraOf(strict).Count >= signals) break;
            var r = Copy(unlikely[i]);
            r.Unlikely = false;
            r.Restored = true;
            r.Failed.Clear();
            strict.Add(r);
            back.Add(i);
        }
        RemoveIndexes(unlikely, back);
    }

    private static void RemoveIndexes(List<MatchRow> list, List<int> idx)
    {
        var drop = idx.ToHashSet();
        var keep = list.Where((_, k) => !drop.Contains(k)).ToList();
        list.Clear();
        list.AddRange(keep);
    }
}
