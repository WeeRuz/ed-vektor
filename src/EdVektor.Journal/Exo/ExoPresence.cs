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

/// <summary>One shown row while the passes adjust it: (species, chance %, genus share %).</summary>
public sealed class Shown
{
    public int Species { get; init; }
    public double? Pct { get; set; }
    public double? Gs { get; set; }
}

/// <summary>From the ranking's shares to the chances shown (EDEXO presenceFloors.ts, candidatePipeline.ts).</summary>
public static class ExoPresence
{
    public const double PresenceFloorPct = 1.0;
    public const double GenusShareFloorPct = 1.0;

    private static double PresenceFloorFor(string id) =>
        id is "concha_concha_labiata" or "brain_trees_brain_tree_lindigoticum" ? 0.3 : PresenceFloorPct;

    private static double Round1(double p) => Exo.JsRound(p * 1000.0) / 10.0;

    private static double R1(double x) => Exo.JsRound(x * 10.0) / 10.0;

    /// <summary>What each genus's shares are multiplied by so the counted signals are all spent.</summary>
    public static Dictionary<string, double> SignalMultipliers(List<(string Genus, double Share)> genusShare, double signals)
    {
        var o = new Dictionary<string, double>();
        var capped = new List<string>();
        for (var round = 0; round <= genusShare.Count; round++)
        {
            var left = signals - capped.Count;
            var rest = genusShare.Where(x => !capped.Contains(x.Genus)).Sum(x => x.Share);
            if (left <= 0 || rest <= 0) break;
            var m = Math.Max(signals, left / rest);
            var grew = false;
            foreach (var (g, s) in genusShare)
            {
                if (capped.Contains(g)) continue;
                o[g] = m;
                if (s * m >= 1.0)
                {
                    capped.Add(g);
                    grew = true;
                }
            }
            if (!grew) break;
        }
        foreach (var g in capped)
        {
            var s = 1.0;
            foreach (var x in genusShare) if (x.Genus == g) { s = x.Share; break; }
            o[g] = Math.Max(signals, 1.0 / s);
        }
        return o;
    }

    private static (Dictionary<int, double> Pct, Dictionary<int, double> GenusSharePct) AttachPresence(ExoDb db, List<MatchRow> rows, ExoBody b, ExoContext ctx, ExoState state)
    {
        var pctOut = new Dictionary<int, double>();
        var gsOut = new Dictionary<int, double>();
        var shownIds = rows.Where(r => !r.Unlikely).Select(r => r.Species).ToList();
        if (shownIds.Count == 0) return (pctOut, gsOut);
        var (ranked, _) = ExoRank.RankOnBody(db, shownIds, b, ctx);
        if (ranked.Count == 0) return (pctOut, gsOut);
        double Pf(int i) => rows.FirstOrDefault(r => r.Species == i)?.PresenceFactor ?? 1.0;
        var scale = state.Signals is { } sg && sg > 0 ? sg : 1.0;
        var total = ranked.Sum(r => r.P);
        var weighted = ranked.Sum(r => r.P * Pf(r.Species));
        var norm = weighted > 0 ? total / weighted : 1.0;
        double Share((int Species, double P, Likelihood L) r) => r.P * Pf(r.Species) * norm;
        var byGenus = new List<(string Genus, double Share)>();
        foreach (var r in ranked)
        {
            var g = db.Species[r.Species].GenusDir;
            var e = byGenus.FindIndex(x => x.Genus == g);
            if (e >= 0) byGenus[e] = (g, byGenus[e].Share + Share(r));
            else byGenus.Add((g, Share(r)));
        }
        var mult = SignalMultipliers(byGenus, scale);
        foreach (var r in ranked)
        {
            var sp = db.Species[r.Species];
            var p = Math.Clamp(Share(r) * (mult.TryGetValue(sp.GenusDir, out var m) ? m : scale), 0.0, 1.0);
            var pct = Round1(p);
            if (sp.Id == "crystalline_shards_crystalline_shards") pct = (state.Signals ?? 1) > 1 ? 6.0 : 48.6;
            pctOut[r.Species] = pct;
        }
        var genusTotal = new Dictionary<string, double>();
        foreach (var r in ranked)
        {
            var g = db.Species[r.Species].GenusDir;
            genusTotal[g] = genusTotal.GetValueOrDefault(g) + r.P * Pf(r.Species);
        }
        foreach (var r in ranked)
        {
            var t = genusTotal.GetValueOrDefault(db.Species[r.Species].GenusDir);
            if (t > 0) gsOut[r.Species] = Round1(r.P * Pf(r.Species) / t);
        }
        var shown = ranked.Select(r => new Shown
        {
            Species = r.Species,
            Pct = pctOut.TryGetValue(r.Species, out var p) ? p : null,
            Gs = gsOut.TryGetValue(r.Species, out var g) ? g : null,
        }).ToList();
        ApplyMeasuredOdds(db, shown, b, state.Genera.Count > 0, ctx.MainStarClass);
        foreach (var s in shown)
        {
            if (s.Pct is { } p) pctOut[s.Species] = p;
            if (s.Gs is { } g) gsOut[s.Species] = g;
        }
        return (pctOut, gsOut);
    }

    /// <summary>The whole chain EDEXO runs on a body after its matcher, best first.</summary>
    public static List<ExoCandidate> RankCandidates(ExoDb db, ExoBody b, ExoContext ctx, ExoState state, List<MatchRow> rows)
    {
        var (pct, gs) = AttachPresence(db, rows, b, ctx, state);
        var sampled = state.Sampled.Select(x => ExoMatcher.ResolveSample(db, x.Genus, x.Species)).OfType<int>().ToList();
        var c = rows.Select(r => new ExoCandidate
        {
            Species = r.Species,
            Chance = r.Unlikely ? null : pct.TryGetValue(r.Species, out var p) ? p / 100.0 : null,
            GenusShare = r.Unlikely ? null : gs.TryGetValue(r.Species, out var g) ? g / 100.0 : null,
            Unlikely = r.Unlikely,
            Sampled = sampled.Contains(r.Species),
            Failed = [.. r.Failed],
            GateUnresolved = r.GateUnresolved,
        }).ToList();

        ExoPost.ApplyGenusBodySplit(db, c, b, ctx);
        ApplyFloors(db, c, state);
        ExoPost.ApplyGenusPrior(db, c, b, ctx, state);
        ExoPost.RescueByGenusPrior(db, c, b, ctx, state);
        ExoPost.VetoUnseenGenera(db, c, b, ctx, state);
        var shown = c.Where(x => !x.Unlikely).Select(x => new Shown { Species = x.Species, Pct = x.Chance * 100.0, Gs = x.GenusShare * 100.0 }).ToList();
        ApplyMeasuredOdds(db, shown, b, state.Genera.Count > 0, ctx.MainStarClass);
        foreach (var s in shown)
            if (c.FirstOrDefault(x => !x.Unlikely && x.Species == s.Species) is { } x)
            {
                x.Chance = s.Pct / 100.0;
                x.GenusShare = s.Gs / 100.0;
            }
        var split = ExoPost.ApplySpeciesSplit(db, c, b, ctx, state);
        CapNamedGenera(db, c, state);
        if (!split.Contains("Concha")) ExoPost.OrderConchaPair(db, c, b);
        ExoPost.Recalibrate(db, c, state.Genera.Count > 0);

        return [.. c.OrderBy(x => x.Unlikely).ThenByDescending(x => x.Chance ?? -1.0).ThenBy(x => db.Species[x.Species].Name, StringComparer.Ordinal)];
    }

    private static readonly (double Up, double Rate)[] ReceptaBySo2 =
        [(1.1, 24.0), (1.2, 52.0), (1.35, 62.0), (1.5, 75.0), (1.75, 79.0), (2.0, 86.0), (3.0, 89.0), (double.PositiveInfinity, 95.0)];

    private static readonly (string Key, double Share)[] TelaShare =
    [
        ("sulphurdioxide|hot", 53.0), ("sulphurdioxide|cold", 70.0), ("carbondioxide|hot", 55.0), ("water|hot", 48.0),
        ("neonrich|cold", 47.0), ("neonrich|cold-nmagma", 48.0), ("methane|cold", 37.0), ("methane|cold-nmagma", 29.0),
        ("neon|cold", 32.0), ("neon|cold-nmagma", 30.0), ("argon|cold", 30.0), ("argon|cold-nmagma", 30.0), ("helium|cold", 28.0),
    ];

    private static readonly (string Atmo, double Share)[] OmentumShare = [("neon", 33.0), ("neonrich", 52.0), ("argon", 31.0), ("methane", 30.0)];

    private static readonly (string Key, (string Sp, double Share)[] Cell)[] ColdVolcanicShare =
    [
        ("ammonia|water", [("tela", 35.0), ("verrata", 61.0)]),
        ("argon|carbon dioxide", [("tela", 21.0), ("scopulum", 28.0)]),
        ("argon|nitrogen", [("tela", 24.0), ("omentum", 28.0)]),
        ("argon|water", [("tela", 32.0), ("verrata", 34.0)]),
        ("helium|ammonia", [("tela", 31.0), ("omentum", 29.0)]),
        ("helium|methane", [("tela", 23.0), ("scopulum", 37.0)]),
        ("helium|water", [("tela", 29.0), ("verrata", 28.0)]),
        ("methane|methane", [("tela", 28.0), ("scopulum", 31.0)]),
        ("methane|nitrogen", [("tela", 29.0), ("omentum", 31.0)]),
        ("neon|ammonia", [("tela", 31.0), ("omentum", 32.0)]),
        ("neon|carbon dioxide", [("tela", 28.0), ("scopulum", 38.0)]),
        ("neon|methane", [("tela", 31.0), ("scopulum", 33.0)]),
        ("neon|nitrogen", [("tela", 29.0), ("omentum", 33.0)]),
        ("neon|water", [("tela", 33.0), ("verrata", 37.0)]),
        ("neonrich|ammonia", [("tela", 49.0), ("omentum", 51.0)]),
        ("neonrich|carbon dioxide", [("tela", 41.0), ("scopulum", 59.0)]),
        ("neonrich|methane", [("tela", 46.0), ("scopulum", 54.0)]),
        ("neonrich|nitrogen", [("tela", 48.0), ("omentum", 52.0)]),
        ("neonrich|water", [("tela", 48.0), ("verrata", 52.0)]),
        ("oxygen|water", [("tela", 33.0), ("verrata", 38.0)]),
        ("sulphurdioxide|water", [("tela", 93.0)]),
    ];

    private static string VolcanismFamily(string? raw)
    {
        var s = (raw ?? "").ToLowerInvariant();
        if (!ReportsVolcanism(s)) return "none";
        foreach (var k in new[] { "water", "nitrogen", "ammonia", "methane", "carbon dioxide", "silicate", "metallic", "rocky" })
            if (s.Contains(k)) return k;
        return "other";
    }

    /// <summary>Where EDEXO's model is measurably wrong, the measured rate (applyMeasuredOdds).</summary>
    public static void ApplyMeasuredOdds(ExoDb db, List<Shown> shown, ExoBody b, bool afterDss, string? mainStarClass)
    {
        var atmo = Letters(FoldSpellingLower(ExoMatcher.ScanAtmosphere(b)));
        if (!afterDss && (atmo == "carbondioxide" || atmo == "oxygen"))
        {
            var so2 = b.AtmosphereComposition.Where(x => AtmosphereCompositionKey(x.Name) == "sulphurdioxide").Select(x => x.Percent).DefaultIfEmpty(0.0).Max();
            double? rate = null;
            if (so2 > 1.0) foreach (var (up, r) in ReceptaBySo2) if (so2 <= up) { rate = r; break; }
            var idx = Enumerable.Range(0, shown.Count).Where(k => db.Species[shown[k].Species].GenusDir == "recepta").ToList();
            if (rate is { } rt && idx.Count > 0)
            {
                var shares = idx.Select(k => shown[k].Gs ?? 100.0 / idx.Count).ToList();
                var sum = shares.Sum();
                if (sum == 0) sum = 1.0;
                for (var j = 0; j < idx.Count; j++) shown[idx[j]].Pct = R1(rt * shares[j] / sum);
            }
        }
        if (!afterDss)
            foreach (var s in shown)
                if (db.Species[s.Species].Id == "anemone_prasinum_bioluminescent" && mainStarClass is not null && atmo == "ammonia"
                    && b.PlanetClass.ToLowerInvariant() == "rocky body")
                    s.Pct = 55.0;
        var t = b.TemperatureK ?? double.NaN;
        var volc = (b.Volcanism ?? "").ToLowerInvariant();
        var nmagma = volc.Contains("nitrogen magma") || volc.Contains("ammonia magma");
        string? branch = double.IsFinite(t) && t >= 300.0 ? "hot" : ReportsVolcanism(b.Volcanism) ? nmagma ? "cold-nmagma" : "cold" : null;
        var fixedShares = new List<(string Id, double Share)>();
        (string Sp, double Share)[]? cell = null;
        if (double.IsFinite(t) && t < 300.0)
        {
            var key = $"{atmo}|{VolcanismFamily(b.Volcanism)}";
            foreach (var (k, v) in ColdVolcanicShare) if (k == key) { cell = v; break; }
        }
        if (cell is not null)
        {
            foreach (var (sp, share) in cell) fixedShares.Add(("bacterium_bacterium_" + sp, share));
        }
        else
        {
            double? Get(string k) { foreach (var (x, v) in TelaShare) if (x == k) return v; return null; }
            double? tela = branch is { } br ? Get($"{atmo}|{br}") ?? (br == "cold-nmagma" ? Get($"{atmo}|cold") : null) : null;
            if (tela is { } ts) fixedShares.Add(("bacterium_bacterium_tela", ts));
            if (nmagma)
                foreach (var (k, s) in OmentumShare) if (k == atmo) { fixedShares.Add(("bacterium_bacterium_omentum", s)); break; }
        }
        double? FixedOf(int k)
        {
            var id = db.Species[shown[k].Species].Id;
            foreach (var (x, v) in fixedShares) if (x == id) return v;
            return null;
        }
        var bac = Enumerable.Range(0, shown.Count).Where(k => db.Species[shown[k].Species].GenusDir == "bacterium").ToList();
        var set = bac.Where(k => FixedOf(k) is not null).ToList();
        var others = bac.Where(k => FixedOf(k) is null).ToList();
        if (set.Count == 0 || bac.Count < 2) return;
        var fixedSum = set.Sum(k => FixedOf(k) ?? 0.0);
        var scale = others.Count == 0 || fixedSum > 100.0 ? 100.0 / fixedSum : 1.0;
        fixedSum *= scale;
        var total = bac.Sum(k => shown[k].Pct ?? 0.0);
        var othersTotal = others.Sum(k => shown[k].Pct ?? 0.0);
        var othersShare = others.Sum(k => shown[k].Gs ?? 0.0);
        var setVals = set.Select(k => (k, (FixedOf(k) ?? 0.0) * scale)).ToList();
        foreach (var (k, sh) in setVals)
        {
            if (total > 0) shown[k].Pct = R1(total * sh / 100.0);
            shown[k].Gs = R1(sh);
        }
        double n = others.Count;
        foreach (var k in others)
        {
            if (total > 0)
            {
                var w = othersTotal > 0 ? (shown[k].Pct ?? 0.0) / othersTotal : 1.0 / n;
                shown[k].Pct = R1(total * (1.0 - fixedSum / 100.0) * w);
            }
            var w2 = othersShare > 0 ? (shown[k].Gs ?? 0.0) / othersShare : 1.0 / n;
            shown[k].Gs = R1((100.0 - fixedSum) * w2);
        }
    }

    /// <summary>
    /// Under 1 % before a DSS, under 1 % of its genus after one: behind "show unlikely". Never the last row of a group,
    /// never a row the model cannot score, never the commander's own sample.
    /// </summary>
    private static void ApplyFloors(ExoDb db, List<ExoCandidate> c, ExoState state)
    {
        var dss = state.Genera.Count > 0;
        var groups = new List<List<int>>();
        if (dss)
        {
            var dirs = new List<string>();
            for (var k = 0; k < c.Count; k++)
            {
                if (c[k].Unlikely) continue;
                var d = db.Species[c[k].Species].GenusDir;
                var p = dirs.IndexOf(d);
                if (p >= 0) groups[p].Add(k);
                else { dirs.Add(d); groups.Add([k]); }
            }
        }
        else groups.Add([.. Enumerable.Range(0, c.Count).Where(k => !c[k].Unlikely)]);
        foreach (var g in groups)
        {
            double? PctOf(ExoCandidate x) => (dss ? x.GenusShare : x.Chance) is { } p ? Exo.JsRound(p * 1000.0) / 10.0 : null;
            var order = g.OrderByDescending(k => PctOf(c[k]) ?? double.PositiveInfinity).ToList();
            var kept = 0;
            foreach (var k in order)
            {
                var pct = PctOf(c[k]);
                var floor = dss ? GenusShareFloorPct : PresenceFloorFor(db.Species[c[k].Species].Id);
                var immune = pct is null || c[k].Sampled;
                if (immune || pct >= floor || kept < 1)
                {
                    kept++;
                    continue;
                }
                c[k].Unlikely = true;
                c[k].Failed.Add(dss ? "Share of its genus~" : "Chance here~");
            }
        }
    }

    /// <summary>After a DSS each named genus is there once: its species' chances add up to at most 100 %.</summary>
    private static void CapNamedGenera(ExoDb db, List<ExoCandidate> c, ExoState state)
    {
        if (state.Genera.Count == 0) return;
        var total = new Dictionary<string, double>();
        foreach (var x in c.Where(x => !x.Unlikely))
            if (x.Chance is { } p)
            {
                var g = db.Species[x.Species].Genus;
                total[g] = total.GetValueOrDefault(g) + p * 100.0;
            }
        foreach (var x in c.Where(x => !x.Unlikely))
            if (x.Chance is { } p && total.TryGetValue(db.Species[x.Species].Genus, out var t) && t > 100.0)
                x.Chance = Exo.JsRound(p * 100.0 * 100.0 / t * 10.0) / 10.0 / 100.0;
    }
}
