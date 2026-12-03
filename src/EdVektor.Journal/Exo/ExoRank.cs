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

public readonly record struct Likelihood(double LogScore, double LogPrior, double LogLik, double Terms);

/// <summary>EDEXO's ranking (speciesLikelihood.ts): P(species | body) by damped naive Bayes over the species' observed habitat, softmaxed across the candidates.</summary>
public static class ExoRank
{
    public const double TermDamping = 0.11;
    public const double AtmosphereTermWeight = 2.0;
    public const double VolcanismTermWeight = 3.0;
    public const double RegionPriorWeight = 0.25;
    public const double BinSmoothing = 0.5;
    public const double BodyTypePriorWeight = 0.48;
    public const double BodyTypeMinCell = 10.0;
    private const double CellSmoothing = 0.5;

    private static double LogSmoothed(double count, double total, double categories) =>
        Math.Log((count + BinSmoothing) / (total + BinSmoothing * categories));

    private static int HistogramBin(List<double> edges, double v)
    {
        var n = 0;
        foreach (var e in edges) { if (v > e) n++; else break; }
        return n;
    }

    private static bool NoAtmosphere(ExoBody b) => CategoricalAtmosphere(b) == "No atmosphere";

    private static string? CategoricalAtmosphere(ExoBody b)
    {
        var raw = (b.AtmosphereType ?? "").Trim();
        var atm = (b.Atmosphere ?? "").Trim();
        var t = raw.Length == 0 ? atm : raw;
        if (t.Length == 0) return null;
        if (t.Equals("no atmosphere", StringComparison.OrdinalIgnoreCase) || t.Equals("none", StringComparison.OrdinalIgnoreCase)
            || atm.Equals("no atmosphere", StringComparison.OrdinalIgnoreCase))
            return "No atmosphere";
        return t;
    }

    /// <summary>The body's value for a profile path, in the profile's units.</summary>
    public static double? NumericValue(string path, ExoBody b)
    {
        var low = path.ToLowerInvariant();
        const string solid = "body.solidComposition.";
        if (path.StartsWith(solid, StringComparison.Ordinal))
        {
            if (b.Composition is not { } c) return null;
            return path[solid.Length..].ToLowerInvariant() switch
            {
                "ice" => c[0] * 100.0,
                "rock" => c[1] * 100.0,
                "metal" => c[2] * 100.0,
                _ => 0.0,
            };
        }
        const string atmoComp = "body.atmosphereComposition.";
        if (path.StartsWith(atmoComp, StringComparison.Ordinal))
        {
            if (NoAtmosphere(b)) return 0.0;
            if (b.AtmosphereComposition.Count == 0) return null;
            var want = path[atmoComp.Length..].ToLowerInvariant();
            foreach (var (n, p) in b.AtmosphereComposition) if (n.ToLowerInvariant() == want) return p;
            return 0.0;
        }
        double? v;
        if (low.EndsWith(".gravity", StringComparison.Ordinal) || low == "body.gravity" || low.Contains("surfacegravity")) v = b.GravityG;
        else if (low.Contains("surfacetemperature") || low.Contains("surfacetemp")) v = b.TemperatureK;
        else if (low.Contains("surfacepressure")) v = b.PressureAtm;
        else if (low.Contains("earthmass")) v = b.MassEm;
        else if (low.Contains("radius") && !low.Contains("semimajor")) v = b.RadiusM / 1000.0;
        else if (low.Contains("semimajor")) v = b.SemiMajorAxisM / Exo.AuM;
        else if (low.Contains("orbitalperiod")) v = b.OrbitalPeriodS / 86_400.0;
        else if (low.Contains("eccentricity")) v = b.Eccentricity;
        else if (low.Contains("orbitalinclination") || low.Contains("orbitalincline")) v = b.InclinationDeg;
        else if (low.Contains("periapsis")) v = b.PeriapsisDeg;
        else if (low.Contains("ascendingnode")) v = b.AscendingNodeDeg;
        else if (low.Contains("meananomaly")) v = b.MeanAnomalyDeg;
        else if (low.Contains("distancefromarrival") || low.Contains("distancetoarrival")) v = b.DistanceLs;
        else if (low.Contains("rotationperiod") || low.Contains("rotationalperiod")) v = b.RotationPeriodS / 86_400.0;
        else v = null;
        return v is { } x && double.IsFinite(x) ? x : null;
    }

    /// <summary>The body's value for a categorical profile path.</summary>
    public static string? CategoricalValue(string path, ExoBody b, ExoContext ctx)
    {
        var low = path.ToLowerInvariant();
        if (low.Contains("host_star") || low.Contains("exo.host"))
        {
            var host = ctx.HostStarType?.Trim();
            if (string.IsNullOrEmpty(host)) return null;
            return PrimarySpectralLetter(host);
        }
        if (low.Contains("atmosphere") && !low.Contains("composition")) return CategoricalAtmosphere(b);
        if (low.Contains("planetclass") || low.Contains("bodytype") || low.Contains("subtype"))
        {
            var s = b.PlanetClass.Trim();
            return s.Length > 0 ? s : null;
        }
        if (low.Contains("volcanism"))
        {
            if (b.Volcanism is not { } raw) return null;
            var s = raw.Trim();
            return s.Length == 0 ? "No volcanism" : s;
        }
        if (low.Contains("terraform"))
        {
            var s = (b.TerraformState ?? "").Trim();
            return s.Length > 0 ? s : null;
        }
        return null;
    }

    private static double? BodyTypeLogPrior(ExoDb db, ExoBody b, string id)
    {
        if (db.BodyTypeLevels.Count == 0) return null;
        var pc = BodyTypePlanetClass(b.PlanetClass);
        var at = BodyTypeAtmosphere(b.AtmosphereType ?? b.Atmosphere ?? "");
        var vo = BodyTypeVolcanism(b.Volcanism ?? "");
        string te;
        if (b.TemperatureK is { } t && double.IsFinite(t))
        {
            var n = 0;
            foreach (var e in db.BodyTypeTEdges) { if (t >= e) n++; else break; }
            te = ((char)('a' + n)).ToString();
        }
        else te = "?";
        var vb = vo == "none" ? "none" : "volc";
        string[] keys = [$"{pc}|{at}|{vo}|{te}", $"{pc}|{at}|{vo}", $"{pc}|{at}|{vb}", $"{pc}|{at}", at];
        for (var level = 0; level < keys.Length; level++)
        {
            if (level >= db.BodyTypeLevels.Count || !db.BodyTypeLevels[level].TryGetValue(keys[level], out var cell)) continue;
            double total = 0, species = 0, categories = 0;
            foreach (var (sid, n) in cell)
            {
                if (!double.IsFinite(n) || n <= 0) continue;
                total += n;
                categories += 1;
                if (sid == id) species = n;
            }
            if (total < BodyTypeMinCell) continue;
            return Math.Log((species + CellSmoothing) / (total + CellSmoothing * Math.Max(categories, 1.0)));
        }
        return null;
    }

    private static double? RegionalCount(ExoDb db, byte? region, string id)
    {
        if (region is not { } r || !db.Regions.TryGetValue(r, out var row)) return null;
        if (db.RegionSpeciesIds is { } vocab && !vocab.Contains(id)) return row.Median;
        return row.Species.GetValueOrDefault(id);
    }

    /// <summary>EDEXO speciesLogScore. Null = the profile cannot say anything. <paramref name="onTerm"/> sees each term added.</summary>
    public static Likelihood? SpeciesLogScore(ExoDb db, ExoSpecies sp, ExoBody b, ExoContext ctx, Action<string, double>? onTerm = null)
    {
        if (db.ProfileOf(sp.Id) is not { } profile || profile.Samples < 1.0) return null;
        double logLik = 0, terms = 0, atmoLog = 0, atmoTerms = 0;
        foreach (var (path, counts) in profile.Hist)
        {
            if (OmitSciencePath(path)) continue;
            if (!db.Edges.TryGetValue(path, out var edges)) continue;
            if (counts.Count != db.Bins) continue;
            if (NumericValue(path, b) is not { } v) continue;
            var total = counts.Sum();
            if (total <= 0) continue;
            var bin = HistogramBin(edges, v);
            var lp = LogSmoothed(bin < counts.Count ? counts[bin] : 0.0, total, db.Bins);
            if (path.ToLowerInvariant().StartsWith("body.atmospherecomposition.", StringComparison.Ordinal))
            {
                atmoLog += lp;
                atmoTerms += 1;
                continue;
            }
            logLik += lp;
            terms += 1;
            onTerm?.Invoke(path, lp);
        }
        if (atmoTerms > 0)
        {
            var t = AtmosphereTermWeight * atmoLog / atmoTerms;
            logLik += t;
            terms += AtmosphereTermWeight;
            onTerm?.Invoke("body.atmosphereComposition", t);
        }
        var scanAtmo = AtmosphereCompositionKey(ExoMatcher.ScanAtmosphere(b));
        var volcanismRequiredHere = scanAtmo.Length > 0 && sp.Criteria.VolcanicOnlyAtmospheres.Any(a => AtmosphereCompositionKey(a) == scanAtmo);
        foreach (var (path, counts) in profile.Cat)
        {
            var isVolc = path.ToLowerInvariant().Contains("volcanism");
            if (volcanismRequiredHere && isVolc || OmitSciencePath(path)) continue;
            if (CategoricalValue(path, b, ctx) is not { } raw) continue;
            var want = BucketCategorical(path, raw);
            if (want.Length == 0) continue;
            double total = 0, hit = 0, categories = 0;
            foreach (var (label, n) in counts)
            {
                if (!double.IsFinite(n) || n <= 0) continue;
                total += n;
                categories += 1;
                if (BucketCategorical(path, label) == want) hit += n;
            }
            if (total <= 0 || categories < 1) continue;
            var lp = LogSmoothed(hit, total, categories);
            var w = isVolc ? VolcanismTermWeight : 1.0;
            logLik += w * lp;
            terms += w;
            onTerm?.Invoke(path, w * lp);
        }
        if (terms == 0) return null;
        var corpus = db.PrevalenceBodies > 0
            ? Math.Log((db.Prevalence.GetValueOrDefault(sp.Id) + 1.0) / (db.PrevalenceBodies + 2.0))
            : Math.Log(1.0 / 108.0);
        var baseP = BodyTypeLogPrior(db, b, sp.Id) is { } share ? BodyTypePriorWeight * share + (1.0 - BodyTypePriorWeight) * corpus : corpus;
        var logPrior = RegionalCount(db, ctx.RegionIndex, sp.Id) is { } rn
            ? RegionPriorWeight * Math.Log(rn + 0.5) + (1.0 - RegionPriorWeight) * baseP
            : baseP;
        return new Likelihood(logPrior + TermDamping * logLik, logPrior, logLik, terms);
    }

    /// <summary>Softmax across the candidates: (species index, probability, likelihood) for the scored ones, best first; the unscored separately.</summary>
    public static (List<(int Species, double P, Likelihood L)> Ranked, List<int> Unscored) RankOnBody(ExoDb db, IEnumerable<int> species, ExoBody b, ExoContext ctx)
    {
        var ranked = new List<(int Species, double P, Likelihood L)>();
        var unscored = new List<int>();
        foreach (var i in species)
        {
            if (SpeciesLogScore(db, db.Species[i], b, ctx) is { } l) ranked.Add((i, 0.0, l));
            else unscored.Add(i);
        }
        if (ranked.Count == 0) return (ranked, unscored);
        var max = ranked.Max(r => r.L.LogScore);
        var sum = 0.0;
        for (var k = 0; k < ranked.Count; k++)
        {
            var p = Math.Exp(ranked[k].L.LogScore - max);
            ranked[k] = (ranked[k].Species, p, ranked[k].L);
            sum += p;
        }
        for (var k = 0; k < ranked.Count; k++)
            ranked[k] = (ranked[k].Species, sum > 0 ? ranked[k].P / sum : 0.0, ranked[k].L);
        ranked = [.. ranked.OrderByDescending(r => r.P).ThenBy(r => db.Species[r.Species].Name, StringComparer.Ordinal)];
        return (ranked, unscored);
    }
}
