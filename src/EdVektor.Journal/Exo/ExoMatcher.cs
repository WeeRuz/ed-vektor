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

/// <summary>One species the matcher kept.</summary>
public sealed class MatchRow
{
    public int Species { get; init; }
    public bool Unlikely { get; set; }
    /// <summary>Multiplies the chance (a soft band the body sits in).</summary>
    public double? PresenceFactor { get; set; }
    public List<string> Failed { get; set; } = [];
    /// <summary>A gate that needs the system's position, stars or bodies could not be judged.</summary>
    public bool GateUnresolved { get; set; }
    /// <summary>Kept once the demotion passes ran out of other genera for the signal count.</summary>
    public bool Restored { get; set; }
}

/// <summary>
/// EDEXO's matcher (matchSpecies.ts): every species' codex conditions against one body. A failed condition is a wall
/// (the species is dropped) or soft (kept, as unlikely). Where the corpus has watched a species grow outside its codex
/// list, the observation overrules the list.
/// </summary>
public static class ExoMatcher
{
    public const double NumericGateTolerance = 0.02;
    private const double OpenLo = -1e15;
    private const double OpenHi = 1e15;
    private const double MinClassObservations = 20.0;
    private const double MinAtmosphereObservations = 10.0;
    private const double MinGravityObservations = 10.0;
    private const double MinVolcanismObservations = 5.0;
    private const double MinTemperatureObservations = 20.0;
    private const double NearTemperatureWindowK = 3.0;
    private const double HostStarMinSamples = 20.0;
    private const double HostStarMinDeterminism = 0.2;
    private const double RequiredGasMinSharePct = 1.0;
    private const double StarOrbitFactor = 0.15;
    private const double ObservedTempToleranceK = 0.5;

    private enum Fit { In, Near, Out }

    private static bool InRange(double v, double? min, double? max) => !(min is { } a && v < a || max is { } b && v > b);

    private static Fit RangeFit(double v, double? min, double? max)
    {
        if (InRange(v, min, max)) return Fit.In;
        var edge = min is { } m && v < m ? m : max ?? 0.0;
        return Math.Abs(v - edge) <= Math.Abs(edge) * NumericGateTolerance ? Fit.Near : Fit.Out;
    }

    private static double? GameGravityLimitG(double? max)
    {
        if (max is not { } m) return null;
        if (!double.IsFinite(m)) return m;
        var ms2 = Math.Round(m * Exo.EarthG * 10.0, MidpointRounding.AwayFromZero) / 10.0;
        return Math.Max(m, ms2 / Exo.EarthG);
    }

    private static double? GameTemperatureCeilingK(double? max) => max is 195.0 ? 195.5 : max;

    private sealed class Fails
    {
        public readonly List<(string Field, bool Soft)> List = [];
        public void Hard(string f) => List.Add((f, false));
        public void Soft(string f) => List.Add((f, true));
        public void SoftIf(string f, bool soft) => List.Add((f, soft));
        public bool IsEmpty => List.Count == 0;
    }

    /// <summary>The scan's atmosphere as the matcher compares it: AtmosphereType without density words, "" when airless.</summary>
    public static string ScanAtmosphere(ExoBody b)
    {
        var t = (b.AtmosphereType ?? "").Trim();
        if (t.Length == 0 || IsNoAtmosphereText(t)) return "";
        return StripAtmosphereDensity(t);
    }

    private static string AtmosphereBucketForEstimator(ExoBody b)
    {
        var t = (b.AtmosphereType ?? "").Trim().ToLowerInvariant();
        var a = (b.Atmosphere ?? "").Trim().ToLowerInvariant();
        var noType = t.Length == 0 || t == "none" || t.Contains("no atmosphere");
        var noText = a.Length == 0 || a == "none" || a.Contains("no atmosphere");
        if (noType && noText) return "none";
        return t.Contains("thin") || a.Contains("thin") ? "thin" : "thick";
    }

    /// <summary>EDEXO's surface temperature band: the measured value, or an estimate when the scan has none.</summary>
    public static (double Lo, double Hi)? PlanetTemperatureBand(ExoBody b)
    {
        if (b.TemperatureK is { } t && double.IsFinite(t)) return (t, t);
        var pc = b.PlanetClass.Trim().ToLowerInvariant();
        var atmo = AtmosphereBucketForEstimator(b);
        double cls;
        if (pc.Contains("icy")) cls = 150.0;
        else if (pc.Contains("high metal content") || pc.Contains("metal rich")) cls = 240.0;
        else if (pc.Contains("rocky")) cls = atmo == "thin" ? 280.0 : 240.0;
        else if (pc.Contains("metal")) cls = 240.0;
        else return null;
        double? au = b.SemiMajorAxisM is { } m && m > 0 ? m / Exo.AuM : null;
        var i = au is { } a ? Math.Min(1.0 / Math.Sqrt(a), 2.5) : 1.0;
        var v = ReportsVolcanism(b.Volcanism) ? 1.0 : 0.0;
        var l = b.TidalLock == true ? 1.0 : 0.0;
        var tMid = cls;
        var delta = tMid * (0.25 + 0.15 * i + 0.05 * v + 0.2 * l);
        double lo = tMid - 0.55 * delta, hi = tMid + 0.45 * delta;
        if (tMid > 500.0) { hi = tMid + 0.35 * delta; lo = tMid - 0.45 * delta; }
        if (atmo == "none") { lo *= 0.98; hi *= 1.02; }
        return (Exo.JsRound(lo), Exo.JsRound(hi));
    }

    private static double? GasSharePercent(ExoBody b, string gas)
    {
        if (b.AtmosphereComposition.Count == 0) return null;
        var want = AtmosphereCompositionKey(gas);
        double? best = null;
        foreach (var (n, p) in b.AtmosphereComposition)
            if (n.Trim().Length > 0 && AtmosphereCompositionKey(n) == want) best = best is { } x ? Math.Max(x, p) : p;
        return best;
    }

    private enum Required { Ok, Trace, Absent }

    private static Required RequiredAtmosphereShare(ExoBody b, string atmo, List<string> required)
    {
        var wanted = required.Where(r => r.Trim().Length > 0).ToList();
        var scanKey = AtmosphereCompositionKey(atmo);
        if (wanted.Any(w => w == atmo || w.Equals(atmo, StringComparison.OrdinalIgnoreCase) || AtmosphereCompositionKey(w) == scanKey)) return Required.Ok;
        if (b.AtmosphereComposition.Count == 0) return Required.Absent;
        double? best = null;
        foreach (var (name, pct) in b.AtmosphereComposition)
        {
            if (name.Trim().Length == 0) continue;
            var key = AtmosphereCompositionKey(name);
            if (wanted.Any(w => w.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) || AtmosphereCompositionKey(w) == key) && (best is null || pct > best))
                best = pct;
        }
        return best switch
        {
            null => Required.Absent,
            >= RequiredGasMinSharePct => Required.Ok,
            _ => Required.Trace,
        };
    }

    private static bool AtmosphereListed(List<string> list, string atmo)
    {
        var key = AtmosphereCompositionKey(atmo);
        return list.Any(a => a.Trim().Length > 0 && (a == atmo || a.Equals(atmo, StringComparison.OrdinalIgnoreCase) || AtmosphereCompositionKey(a) == key));
    }

    // ---- what the corpus has seen -----------------------------------------------------------------

    private static bool ObservedOnPlanetClass(ExoDb db, ExoSpecies sp, string cls)
    {
        if (db.ProfileOf(sp.Id)?.CatOf("body.subType") is not { } counts) return false;
        var want = PlanetClassKey(cls);
        if (want.Length == 0) return false;
        return counts.Where(x => x.Count > 0 && PlanetClassKey(x.Label) == want).Sum(x => x.Count) >= MinClassObservations;
    }

    private static string AtmosphereObservationKey(string v)
    {
        var t = v.Trim().ToLowerInvariant().Replace('_', ' ');
        if (t.Length == 0 || IsNoAtmosphereText(t)) return "";
        return AtmosphereCompositionKey(StripAtmosphereDensity(t));
    }

    private static bool ObservedUnderAtmosphere(ExoDb db, ExoSpecies sp, string atmo)
    {
        if (db.ProfileOf(sp.Id)?.CatOf("body.atmosphereType") is not { } counts) return false;
        var key = AtmosphereObservationKey(atmo);
        double total = 0, seen = 0;
        foreach (var (label, n) in counts)
        {
            if (n <= 0) continue;
            total += n;
            if (AtmosphereObservationKey(label) == key) seen += n;
        }
        return total > 0 && seen >= MinAtmosphereObservations;
    }

    /// <summary>(count in the value's bin, bin low, bin high) of a display histogram.</summary>
    private static (double N, double Lo, double Hi)? ObservedInBin(ExoDb db, ExoSpecies sp, string path, double? value, double floor)
    {
        if (value is not { } v || !double.IsFinite(v)) return null;
        if (db.ProfileOf(sp.Id) is not { } p || !p.Disp.TryGetValue(path, out var h)) return null;
        if (h.Counts.Count == 0 || h.Max <= h.Min || v < h.Min || v > h.Max) return null;
        var bins = h.Counts.Count;
        var step = (h.Max - h.Min) / bins;
        var i = Math.Min((int)Math.Floor((v - h.Min) / step), bins - 1);
        var n = h.Counts[i];
        return n >= floor ? (n, h.Min + step * i, h.Min + step * (i + 1)) : null;
    }

    private static bool ObservedWithVolcanism(ExoDb db, ExoSpecies sp, string? volcanism)
    {
        if (db.ProfileOf(sp.Id)?.CatOf("body.volcanismType") is not { } counts) return false;
        var key = VolcanismKey(volcanism);
        double total = 0, seen = 0;
        foreach (var (label, n) in counts)
        {
            if (n <= 0) continue;
            total += n;
            if (VolcanismKey(label) == key) seen += n;
        }
        return total > 0 && seen >= MinVolcanismObservations;
    }

    /// <summary>Profile bodies within a few kelvin of <paramref name="kelvin"/>, on the near side of a codex edge.</summary>
    private static double? ObservedNearTemperature(ExoDb db, ExoSpecies sp, double kelvin, double? below, double? above)
    {
        const string path = "body.surfaceTemperature";
        if (db.ProfileOf(sp.Id) is not { } p || p.HistOf(path) is not { } counts || !db.Edges.TryGetValue(path, out var edges)) return null;
        if (counts.Count != edges.Count + 1) return null;
        Numeric? num = p.Num.TryGetValue(path, out var nn) ? nn : null;
        var lo = kelvin - NearTemperatureWindowK;
        var hi = kelvin + NearTemperatureWindowK;
        if (below is { } b) hi = Math.Min(hi, b);
        if (above is { } a) lo = Math.Max(lo, a);
        if (hi <= lo) return 0.0;
        var credited = 0.0;
        for (var i = 0; i < counts.Count; i++)
        {
            var n = counts[i];
            if (n == 0) continue;
            var bLo = i == 0 ? num?.Min ?? edges[0] : edges[i - 1];
            var bHi = i == edges.Count ? num?.Max ?? edges[^1] : edges[i];
            var width = bHi - bLo;
            if (width <= 0) continue;
            var straddles = below is { } e1 && bHi > e1 && bLo < e1 || above is { } e2 && bLo < e2 && bHi > e2;
            if (straddles)
            {
                double? beyond = below is not null ? (i >= 1 ? counts[i - 1] : null) : (i + 1 < counts.Count ? counts[i + 1] : null);
                if (beyond is null or 0.0) continue;
            }
            var overlap = Math.Min(hi, bHi) - Math.Max(lo, bLo);
            if (overlap > 0) credited += n * overlap / width;
        }
        return credited;
    }

    /// <summary>(straddles the edge, profile bodies near it on this side).</summary>
    private static (bool Straddles, double? Near) SightingsBeyondEdge(ExoDb db, ExoSpecies sp, (double N, double Lo, double Hi) bin, double kelvin, double? lo, double? hi)
    {
        if (lo is { } l && kelvin < l)
        {
            if (bin.Hi <= l) return (false, null);
            return (true, ObservedNearTemperature(db, sp, kelvin, l, null));
        }
        if (hi is { } h && kelvin > h)
        {
            if (bin.Lo >= h) return (false, null);
            return (true, ObservedNearTemperature(db, sp, kelvin, null, h));
        }
        return (false, null);
    }

    /// <summary>Whether a year of EDDN finds reached this far out, and whether there is a range to judge by.</summary>
    private static (bool Seen, bool Has) EddnSeenThisFarOut(ExoDb db, ExoSpecies sp, double kelvin, double? lo, double? hi, bool linked)
    {
        (double Min, double Max)? range = null;
        if (db.EddnRanges.TryGetValue(sp.Id, out var r))
            range = linked ? r.Linked is { } lk ? (lk.Min, lk.Max) : null : (r.MinK, r.MaxK);
        if (range is not { } rr) return (true, false);
        if (!double.IsFinite(kelvin)) return (true, true);
        if (lo is { } l && kelvin < l) return (rr.Min <= kelvin + 0.5, true);
        if (hi is { } h && kelvin > h) return (rr.Max >= kelvin - 0.5, true);
        return (true, true);
    }

    private enum HostVerdict { Unknown, Observed, Never }

    private static HostVerdict HostStarVerdict(ExoDb db, ExoSpecies sp, string? host)
    {
        if (HostStarClassKey(host) is not { } cls) return HostVerdict.Unknown;
        var there = db.HostSeen.TryGetValue(sp.Id, out var m) ? m.GetValueOrDefault(cls) : 0.0;
        var profile = db.ProfileOf(sp.Id);
        double total = 0, seen = 0;
        if (profile?.CatOf("exo.host_star_spectral_primary") is { } counts)
            foreach (var (label, n) in counts)
            {
                if (n <= 0) continue;
                if (HostStarClassKey(label) is { } k)
                {
                    total += n;
                    if (k == cls) seen += n;
                }
            }
        if (total <= 0 || total < HostStarMinSamples) return there > 0 ? HostVerdict.Observed : HostVerdict.Unknown;
        if (seen > 0 || there > 0) return HostVerdict.Observed;
        return profile?.HostDeterminism is { } d && d >= HostStarMinDeterminism ? HostVerdict.Never : HostVerdict.Unknown;
    }

    private static Dictionary<string, double>? Shares(List<(string Name, double Percent)> rows, string prefix)
    {
        if (rows.Count == 0) return null;
        var m = new Dictionary<string, double>();
        foreach (var (name, pct) in rows)
        {
            var n = Letters(name);
            if (n.Length > 0 && double.IsFinite(pct))
            {
                var k = prefix + n;
                m[k] = m.TryGetValue(k, out var e) ? Math.Max(e, pct) : pct;
            }
        }
        return m;
    }

    [ThreadStatic] private static ExoBody? _sharesOf;
    [ThreadStatic] private static Dictionary<string, double>? _gasShares, _matShares;

    private static bool MeasuredExclusion(ExoDb db, ExoSpecies sp, ExoBody b, ExoContext ctx)
    {
        if (!db.Exclusions.TryGetValue(sp.Id, out var rules)) return false;
        // The same body is asked about every species: its shares are worked out once.
        if (!ReferenceEquals(_sharesOf, b))
        {
            _gasShares = Shares(b.AtmosphereComposition, "gas_");
            _matShares = Shares(b.Materials, "mat_");
            _sharesOf = b;
        }
        var gas = _gasShares;
        var mat = _matShares;
        var region = ctx.RegionIndex is { } ri ? db.RegionName(ri) : null;
        var host = HostStarClassKey(ctx.HostStarType);
        double? Num(string name)
        {
            double? v = name switch
            {
                "temp" => b.TemperatureK,
                "mass" => b.MassEm,
                "sma_ls" => b.SemiMajorAxisM / Exo.LightSecondM,
                "orb_d" => b.OrbitalPeriodS is { } s ? Math.Abs(s) / 86_400.0 : null,
                "dist_ls" => b.DistanceLs,
                "grav_g" => b.GravityMs2 / Exo.EarthG,
                "c_metal" => b.Composition?[2],
                "press_atm" => b.PressurePa / 101_325.0,
                "radius_km" => b.RadiusM / 1000.0,
                "ecc" => b.Eccentricity,
                "rot_d" => b.RotationPeriodS is { } r ? Math.Abs(r) / 86_400.0 : null,
                "c_ice" => b.Composition?[0],
                "c_rock" => b.Composition?[1],
                _ => null,
            };
            return v is { } x && double.IsFinite(x) ? x : null;
        }
        string? Text(string name) => name switch
        {
            "parent" => ctx.ParentKind,
            "host" => host,
            "main" => ctx.MainStarClass,
            "region" => region,
            _ => null,
        };
        return rules.Any(rule => rule.When.All(c =>
        {
            if (c.Op == "=") return Text(c.Value) is { } t && t == c.IsStr;
            double? have = c.Value.StartsWith("gas_", StringComparison.Ordinal) ? gas is null ? null : gas.GetValueOrDefault(c.Value)
                : c.Value.StartsWith("mat_", StringComparison.Ordinal) ? mat is null ? null : mat.GetValueOrDefault(c.Value)
                : Num(c.Value);
            return have is { } h && c.IsNum is { } isv && (c.Op == "<=" ? h <= isv : h >= isv);
        }));
    }

    private static bool EvaluatePresenceBranch(Criteria br, ExoBody b, (double Lo, double Hi)? band)
    {
        var parts = 0;
        if (br.VolcanismActiveRequired)
        {
            if (!PresenceReportsVolcanism(b.Volcanism)) return false;
            parts++;
        }
        if (br.SurfaceTemperatureK is { } r)
        {
            if (b.TemperatureK is { } t && double.IsFinite(t))
            {
                if (!InRange(t, r.Min, r.Max)) return false;
            }
            else if (band is { } bd)
            {
                if (!(bd.Lo <= (r.Max ?? double.PositiveInfinity) && (r.Min ?? double.NegativeInfinity) <= bd.Hi)) return false;
            }
            else return false;
            parts++;
        }
        if (br.PlanetClassAnyOf.Count > 0)
        {
            if (b.PlanetClass.Length == 0 || !br.PlanetClassAnyOf.Contains(b.PlanetClass)) return false;
            parts++;
        }
        if (br.SurfaceGravity is { HasAny: true } gr)
        {
            if (b.GravityG is not { } g || !InRange(g, gr.Min, gr.Max)) return false;
            parts++;
        }
        if (br.SurfacePressure is { HasAny: true } pr)
        {
            if (b.PressureAtm is not { } p || !double.IsFinite(p) || !InRange(p, pr.Min, pr.Max)) return false;
            parts++;
        }
        if (br.Landable is { } land)
        {
            if (b.Landable != land) return false;
            parts++;
        }
        return parts > 0;
    }

    /// <summary>Ok(presence factor) when every condition holds, else the failures (soft only?, failed fields).</summary>
    public static (bool Ok, double? Factor, bool SoftOnly, List<string> Failed) SpeciesMatches(ExoDb db, ExoSpecies sp, ExoBody b, ExoContext ctx)
    {
        var c = sp.Criteria;
        var fails = new Fails();
        double? presenceFactor = null;

        // Planet class.
        if (b.PlanetClass.Length == 0) fails.Hard("PlanetClass");
        if (c.PlanetClassAnyOf.Count == 0)
        {
            if (!sp.IsBacterium) fails.Hard("PlanetClass");
        }
        else if (b.PlanetClass.Length > 0
            && !c.PlanetClassAnyOf.Any(v => v.Trim().Equals("all", StringComparison.OrdinalIgnoreCase))
            && !c.PlanetClassAnyOf.Contains(b.PlanetClass)
            && !ObservedOnPlanetClass(db, sp, b.PlanetClass))
        {
            fails.Soft("PlanetClass");
        }

        // Atmosphere.
        var atmo = ScanAtmosphere(b);
        double? pAtm = b.PressureAtm is { } pa && double.IsFinite(pa) ? pa : null;
        var volcanismKnown = b.Volcanism is not null;
        if (c.AtmosphereTypeAnyOf.Count > 0)
        {
            var allowed = c.AtmosphereTypeAnyOf;
            if (AllowlistMeansAnyThin(allowed) && c.AtmospherePressureCategory == "thin")
            {
                if (atmo.Length == 0) fails.Hard("AtmosphereType");
                else
                {
                    var thinOk = pAtm is { } p ? p <= Exo.ThinAtmosphereMaxAtm : AtmosphereBucketForEstimator(b) == "thin";
                    if (!thinOk)
                    {
                        var near = pAtm is { } p2 && RangeFit(p2, null, Exo.ThinAtmosphereMaxAtm) == Fit.Near;
                        fails.SoftIf("AtmosphereType", near);
                    }
                }
            }
            else if (allowed.Any(v => v.Trim().Equals("all", StringComparison.OrdinalIgnoreCase))) { }
            else
            {
                var vacuumAllowed = allowed.Any(a => a.Trim().Length == 0);
                if (atmo.Length == 0 && !vacuumAllowed) fails.Hard("AtmosphereType");
                else
                {
                    var matches = atmo.Length == 0 && vacuumAllowed || atmo.Length > 0 && AtmosphereListed(allowed, atmo);
                    var scanKey = AtmosphereCompositionKey(atmo);
                    var volcanicOnly = !matches && atmo.Length > 0 && c.VolcanicOnlyAtmospheres.Any(a => AtmosphereCompositionKey(a) == scanKey);
                    if (volcanicOnly && !PresenceReportsVolcanism(b.Volcanism)) fails.Soft("AtmosphereType");
                    else if (volcanicOnly) { }
                    else if (!matches)
                    {
                        var observed = ObservedUnderAtmosphere(db, sp, atmo);
                        var barred = observed && c.OffListAtmosphereNeedsVolcanism && volcanismKnown && !PresenceReportsVolcanism(b.Volcanism);
                        if (barred || !observed) fails.Soft("AtmosphereType");
                    }
                }
            }
        }

        // How much of the air is the gas.
        if (c.AtmosphereGasSharePct.Count > 0 && b.AtmosphereComposition.Count > 0)
            foreach (var band0 in c.AtmosphereGasSharePct)
            {
                var pct = GasSharePercent(b, band0.Gas) ?? 0.0;
                if (band0.Min is { } mn && pct < mn || band0.Max is { } mx && pct > mx) fails.Soft("AtmosphereGas");
            }
        if (c.AtmosphereTypeRequiredAnyOf.Count > 0 && RequiredAtmosphereShare(b, atmo, c.AtmosphereTypeRequiredAnyOf) != Required.Ok)
            fails.Soft("AtmosphereType");

        if (c.Landable == true && b.Landable == false) fails.Hard("Landable");

        // Volcanism.
        var genusNeedsVolcano = sp.GenusDir == "brain-tree";
        var hasFrags = c.VolcanismIncludes.Count > 0;
        var intensityListed = hasFrags && c.VolcanismIncludes.All(f =>
        {
            var t = f.TrimStart().ToLowerInvariant();
            return (t.StartsWith("major", StringComparison.Ordinal) || t.StartsWith("minor", StringComparison.Ordinal)) && t.Length > 5 && char.IsWhiteSpace(t[5]);
        });
        if ((genusNeedsVolcano || hasFrags || c.VolcanismActiveRequired) && !ReportsVolcanism(b.Volcanism)) fails.Hard("Volcanism");
        if (hasFrags && !VolcanismMatchesFragments(b.Volcanism, c.VolcanismIncludes)
            && (intensityListed || !ObservedWithVolcanism(db, sp, b.Volcanism)))
            fails.Hard("Volcanism");

        // Gravity.
        if (c.SurfaceGravity is { } gr && b.GravityG is { } g)
        {
            var fit = RangeFit(g, gr.Min, GameGravityLimitG(gr.Max));
            if (fit != Fit.In && ObservedInBin(db, sp, "body.gravity", g, MinGravityObservations) is null)
                fails.SoftIf("SurfaceGravity", fit == Fit.Near);
        }

        // Host and colour star.
        var host = ctx.HostStarType?.Trim() is { Length: > 0 } hs ? hs : null;
        var verdict = host is not null ? HostStarVerdict(db, sp, host) : HostVerdict.Unknown;
        if (verdict == HostVerdict.Never && sp.ColourSource == "material") verdict = HostVerdict.Unknown;
        if (verdict == HostVerdict.Never && ctx.MainStarClass is { } main && HostStarVerdict(db, sp, main) == HostVerdict.Observed)
            verdict = HostVerdict.Observed;
        if (sp.StarColourNull.Count > 0 && host is not null)
        {
            var keys = SpectralKeys(host);
            static string Family(string k)
            {
                var u = k.ToUpperInvariant();
                var restAlpha = u.Length > 1 && u[1..].All(ch => ch is >= 'A' and <= 'Z');
                if (u.StartsWith('D') && restAlpha) return "D";
                if (u.StartsWith('W') && restAlpha) return "W";
                return u;
            }
            var excluded = keys.Any(k => sp.StarColourNull.Any(n => n.ToUpperInvariant() == k.ToUpperInvariant() || n.ToUpperInvariant() == Family(k)));
            if (excluded && verdict != HostVerdict.Observed) fails.Soft("StarType");
        }
        if (verdict == HostVerdict.Never && host is not null) fails.Soft("StarType");
        if (verdict != HostVerdict.Never && ctx.ColourStarType?.Trim() is { Length: > 0 } colour
            && ColourStarClassKey(colour) is { } cls && db.ColourStarNever.TryGetValue(sp.Id, out var never) && never.ContainsKey(cls))
            fails.Soft("StarType");
        if (sp.Genus.Trim().Equals("stratum", StringComparison.OrdinalIgnoreCase) && sp.Id != "stratum_stratum_araneamus"
            && ctx.ColourCandidateStarTypes.Count > 0 && ctx.ColourCandidateStarTypes.All(t => ColourStarClassKey(t) == "A"))
            fails.Soft("StarType");

        if (MeasuredExclusion(db, sp, b, ctx)) fails.Soft("Never found here");

        if (c.OrbitDistanceFromParentStarLs is { } orb && (orb.Min is not null || orb.Max is not null) && ctx.OrbitDistanceLs is { } ov)
        {
            var fit = RangeFit(ov, orb.Min, orb.Max);
            (double FromLs, double Factor)? step = orb.Min is { } om && ov < om
                ? orb.SoftBelow.Cast<(double, double)?>().FirstOrDefault(s => ov >= s!.Value.Item1) : null;
            if (fit != Fit.In && step is { } st) presenceFactor = st.Factor;
            else if (fit != Fit.In) fails.Soft("Orbit");
        }

        if (c.SystemAddressAnyOf.Count > 0 && !(ctx.SystemAddress is { } addr && c.SystemAddressAnyOf.Contains(addr))) fails.Hard("Location");

        if (c.DistanceFromArrivalLs is { HasAny: true } arr)
        {
            if (b.DistanceLs is not { } dv || !double.IsFinite(dv)) fails.Soft("Arrival");
            else
            {
                var fit = RangeFit(dv, arr.Min, arr.Max);
                if (fit != Fit.In) fails.SoftIf("Arrival", fit == Fit.Near);
            }
        }

        if (c.AtmospherePressureCategory is { } cat && pAtm is { } pp)
        {
            var airless = pp < 1e-6 && atmo.Length == 0;
            if (cat == "thin" && airless && c.AtmosphereTypeAnyOf.Count == 0) fails.Hard("SurfacePressure");
            else if (cat == "thin" && pp > Exo.ThinAtmosphereMaxAtm) fails.SoftIf("SurfacePressure", RangeFit(pp, null, Exo.ThinAtmosphereMaxAtm) == Fit.Near);
            else if (cat == "thick" && pp <= Exo.ThinAtmosphereMaxAtm) fails.SoftIf("SurfacePressure", RangeFit(pp, Exo.ThinAtmosphereMaxAtm, null) == Fit.Near);
        }

        if (c.GeologicalSignalIncludes.Count > 0 && ctx.SignalHints.Count > 0)
        {
            var ok = c.GeologicalSignalIncludes.Any(f0 =>
            {
                var f = f0.Trim().ToLowerInvariant();
                return f.Length > 0 && ctx.SignalHints.Any(h => h.Contains(f));
            });
            if (!ok) fails.Hard("Signals");
        }

        // Region: the rarity-tier verdict first, the regional share as the fallback.
        if (ctx.RegionIndex is { } idx)
        {
            (string Presence, double Count)? tier = db.RegionName(idx) is not null && db.RegionTier.TryGetValue(idx, out var tm) && tm.TryGetValue(sp.Id, out var tv) ? tv : null;
            if (tier is { } tr)
            {
                var loggedHere = tr.Presence == "absent" && tr.Count >= 1 && fails.IsEmpty;
                if (tr.Presence == "absent" && !loggedHere) fails.Soft("Region");
            }
            else if (db.RegionShare.TryGetValue(idx, out var sm) && sm.TryGetValue(sp.Id, out var sv) && sv.Presence == "absent")
                fails.Soft("Region");
        }

        // speciesMatchesCriteria: temperature, orbit, pressure, the corpus envelope.
        var band = PlanetTemperatureBand(b);
        if (c.PresenceAnyOf.Count > 0 && !c.PresenceAnyOf.Any(br => EvaluatePresenceBranch(br, b, band))) fails.Hard("Presence");

        double? temp = b.TemperatureK is { } tk && double.IsFinite(tk) ? tk : null;
        if (c.SurfaceTemperatureK is { HasAny: true } tr0)
        {
            var (min, max) = (tr0.Min, tr0.Max);
            var lo = min ?? OpenLo;
            var hi = GameTemperatureCeilingK(max) ?? OpenHi;
            if (band is not { } bd) fails.Hard("SurfaceTemperature");
            else if (!(bd.Lo <= hi && lo <= bd.Hi))
            {
                var tlo = lo == OpenLo ? OpenLo : lo - Math.Abs(lo) * NumericGateTolerance;
                var thi = hi == OpenHi ? OpenHi : hi + Math.Abs(hi) * NumericGateTolerance;
                var near = bd.Lo <= thi && tlo <= bd.Hi;
                var observed = ObservedInBin(db, sp, "body.surfaceTemperature", temp, MinTemperatureObservations);
                var ceil = GameTemperatureCeilingK(max);
                var edge = observed is { } o ? SightingsBeyondEdge(db, sp, o, temp ?? 0, min, ceil) : ((bool, double?)?)null;
                var beyond = edge is { } e && (!e.Item1 || e.Item2 is not { } nn || nn >= MinTemperatureObservations);
                var eddn = observed is not null ? EddnSeenThisFarOut(db, sp, temp ?? 0, min, ceil, false) : ((bool, bool)?)null;
                if (observed is not null && beyond && eddn is { } ed && !ed.Item1 && ed.Item2) fails.Soft("SurfaceTemperature");
                else if (observed is not null && beyond) { }
                else if (observed is not null) fails.Soft("SurfaceTemperature");
                else fails.SoftIf("SurfaceTemperature", near);
            }
            else if (sp.TemperatureCeilingSharedWith is not null && temp == hi) fails.Soft("SurfaceTemperature");
        }

        double? orbitFactor = null;
        if (c.SoftMaxSemiMajorAxisLs is { } smaMax)
        {
            if (ctx.OrbitsAStar == true) orbitFactor = StarOrbitFactor;
            else if (b.SemiMajorAxisM is { } sma && double.IsFinite(sma) && sma > 0 && sma / Exo.LightSecondM > smaMax) fails.Soft("Orbit");
        }

        if (c.SoftNoVolcanism && volcanismKnown && PresenceReportsVolcanism(b.Volcanism)) fails.Soft("Volcanism");

        var linkedMax = GameTemperatureCeilingK(c.LinkedMaxTempK);
        var linkedMin = c.LinkedMinTempK;
        if (linkedMax is not null || linkedMin is not null)
        {
            bool applies;
            if (c.LinkedAtmosphereAnyOf.Count > 0)
            {
                var vacuum = c.LinkedAtmosphereAnyOf.Any(a => a.Trim().Length == 0);
                applies = atmo.Length == 0 && vacuum || AtmosphereListed(c.LinkedAtmosphereAnyOf, atmo);
            }
            else applies = c.AtmosphereTypeAnyOf.Count > 0;
            if (applies)
            {
                if (band is not { } bd) fails.Hard("SurfaceTemperature");
                else if (linkedMax is { } lm && bd.Hi > lm || linkedMin is { } ln && bd.Lo < ln)
                {
                    var raw = ObservedInBin(db, sp, "body.surfaceTemperature", temp, MinTemperatureObservations);
                    var t = temp ?? 0;
                    var check = raw is { } o ? SightingsBeyondEdge(db, sp, o, t, linkedMin, linkedMax) : ((bool, double?)?)null;
                    var eddn = raw is not null ? EddnSeenThisFarOut(db, sp, t, linkedMin, linkedMax, true) : ((bool, bool)?)null;
                    var eddnSeenNotFalse = eddn is not { } ed || ed.Item1;
                    var observed = raw is not null
                        && check is { } ck && (!ck.Item1 || ck.Item2 is not { } nn || nn >= MinTemperatureObservations)
                        && eddnSeenNotFalse;
                    if (raw is not null && !observed) fails.Soft("SurfaceTemperature");
                    else if (observed) { }
                    else if (linkedMax is { } m1 && bd.Hi > m1) fails.SoftIf("SurfaceTemperature", RangeFit(bd.Hi, null, m1) == Fit.Near);
                    else if (linkedMin is { } m2 && bd.Lo < m2) fails.SoftIf("SurfaceTemperature", RangeFit(bd.Lo, m2, null) == Fit.Near);
                }
            }
        }

        if (c.SurfacePressure is { HasAny: true } spr)
        {
            if (b.PressurePa is not { } rawP) fails.Hard("SurfacePressure");
            else if (RangeFit(rawP / 101_325.0, spr.Min, spr.Max) != Fit.In) fails.Soft("SurfacePressure");
        }

        if (c.MaxPressureByAtmosphere.Count > 0 && b.PressurePa is { } rawPa)
        {
            var here = Letters(FoldSpellingLower(atmo));
            foreach (var (k, cap) in c.MaxPressureByAtmosphere)
                if (AtmosphereTypeKey(k) == here)
                {
                    if (rawPa / 101_325.0 > cap) fails.Soft("SurfacePressure");
                    break;
                }
        }

        double? envelopeFactor = null;
        if (temp is { } t2 && fails.IsEmpty && db.FirmEdges.TryGetValue(sp.Id, out var fe)
            && (fe.Lo is { } flo && t2 < flo || fe.Hi is { } fhi && t2 > fhi))
            fails.Soft("FirmTemperature");
        if (sp.ObservedTemperatureK is { } ot && temp is { } t3 && fails.IsEmpty
            && (t3 < ot.Min - ObservedTempToleranceK || t3 > ot.Max + ObservedTempToleranceK))
        {
            if (db.EnvelopeFactor.TryGetValue(sp.Id, out var f)) envelopeFactor = f;
            else fails.Soft("ObservedTemperature");
        }

        if (!fails.IsEmpty)
        {
            var softOnly = fails.List.All(x => x.Soft);
            return (false, null, softOnly, [.. fails.List.Select(x => x.Field + (x.Soft ? "~" : "!"))]);
        }
        double? factor = presenceFactor is null && envelopeFactor is null && orbitFactor is null
            ? null : (presenceFactor ?? 1.0) * (envelopeFactor ?? 1.0) * (orbitFactor ?? 1.0);
        return (true, factor, false, []);
    }

    // ---- the DSS, the commander's samples, and the run over every species -----------------------

    private static readonly (string Key, string Alias)[] GenusAliases =
    [
        ("amphoraplant", "amphora"),
        ("codexentventsname", "amphora"),
        ("codexentbarnaclesname", "thargoidbarnacles"),
        ("barnacles", "thargoidbarnacles"),
        ("barnacle", "thargoidbarnacles"),
        ("codexentthargoidcoralname", "thargoidcoral"),
        ("coral", "thargoidcoral"),
        ("codexentthargoidspirename", "thargoidspires"),
        ("codexentthargoidspiresname", "thargoidspires"),
        ("spires", "thargoidspires"),
    ];

    public static HashSet<string> HintKeys(IEnumerable<string> hints)
    {
        var keys = new HashSet<string>();
        foreach (var h in hints)
        {
            var raws = new List<string> { h };
            if (GenusNameForCodexToken(h) is { } n) raws.Add(n);
            foreach (var raw in raws)
            {
                if (raw.Trim().Length == 0) continue;
                keys.UnionWith(GenusVariantKeys(raw));
                var f = GenusFold(raw);
                foreach (var (k, a) in GenusAliases) if (k == f) { keys.Add(a); break; }
                if (f.Contains("bacterial")) keys.UnionWith(["bacterium", "bacteria", "bacterial"]);
            }
        }
        return keys;
    }

    /// <summary>The species of a genus named by the DSS.</summary>
    public static bool GenusNamed(ExoSpecies sp, HashSet<string> keys) =>
        new[] { sp.Genus, sp.GenusDir }.Any(part => part.Trim().Length > 0 && GenusVariantKeys(part).Any(keys.Contains));

    private static string NormOrganicLabel(string s)
    {
        var sb = new System.Text.StringBuilder();
        var depth = 0;
        foreach (var ch in s.Trim().ToLowerInvariant())
        {
            if (ch == '(') depth++;
            else if (ch == ')') depth = Math.Max(depth - 1, 0);
            else if (depth == 0) sb.Append(ch);
        }
        return Squash(sb.ToString());
    }

    /// <summary>The species a sample names.</summary>
    public static int? ResolveSample(ExoDb db, string genus, string species)
    {
        var keys = HintKeys([genus]);
        var dirs = db.Species.Where(s => GenusNamed(s, keys)).Select(s => s.GenusDir).Distinct().ToList();
        if (dirs.Count != 1) return null;
        var dir = dirs[0];
        var nl = NormOrganicLabel(species);
        if (nl.Length == 0) return null;
        var hits = Enumerable.Range(0, db.Species.Count)
            .Where(i => db.Species[i].GenusDir == dir)
            .Where(i =>
            {
                var nd = NormOrganicLabel(GameOrderSpeciesName(db.Species[i].Name));
                return nd == nl || nd.Contains(nl) || nl.Contains(nd);
            }).ToList();
        if (hits.Count == 1) return hits[0];
        var exact = hits.Where(i => NormOrganicLabel(GameOrderSpeciesName(db.Species[i].Name)) == nl).ToList();
        return exact.Count == 1 ? exact[0] : null;
    }

    /// <summary>matchDatabaseToScan: the species the body can carry, with the demotion passes.</summary>
    public static List<MatchRow> MatchBody(ExoDb db, ExoBody b, ExoContext ctx, ExoState state)
    {
        var keys = HintKeys(state.Genera);
        var dss = state.Genera.Count > 0;
        var locks = state.Sampled.Select(x => ResolveSample(db, x.Genus, x.Species)).OfType<int>().ToList();
        var lockedDirs = locks.Select(i => db.Species[i].GenusDir).ToList();
        var dssBacterium = state.Genera.Any(h =>
        {
            var l = h.Trim().ToLowerInvariant();
            return l == "bacterium" || l.Contains("bacteria") || l.Contains("bacterial");
        });
        var sampledNonBacterium = locks.Any(i => !db.Species[i].GenusDir.Trim().Equals("bacterium", StringComparison.OrdinalIgnoreCase));

        var rows = new List<MatchRow>();
        var namedDirs = new List<string>();
        for (var i = 0; i < db.Species.Count; i++)
        {
            var sp = db.Species[i];
            var keep = !dss || GenusNamed(sp, keys);
            var pos = lockedDirs.IndexOf(sp.GenusDir);
            if (pos >= 0) keep = keep && locks[pos] == i;
            if (keep && sp.IsBacterium && !dssBacterium && sampledNonBacterium) keep = false;
            if (sp.Criteria.OutsideSignalCount) keep = true;
            if (sp.DssOnly && !(dss && GenusNamed(sp, keys))) keep = false;
            if (!keep) continue;
            if (dss && !namedDirs.Contains(sp.GenusDir)) namedDirs.Add(sp.GenusDir);
            if (sp.DssOnly)
            {
                rows.Add(new MatchRow { Species = i });
                continue;
            }
            var (ok, factor, softOnly, failed) = SpeciesMatches(db, sp, b, ctx);
            if (ok) rows.Add(new MatchRow { Species = i, PresenceFactor = factor });
            else if (softOnly) rows.Add(new MatchRow { Species = i, Unlikely = true, Failed = failed });
        }
        var strict = rows.Where(r => !r.Unlikely).ToList();
        var unlikely = rows.Where(r => r.Unlikely).ToList();
        ExoDemote.RunDemotionPasses(db, b, ctx, state, strict, unlikely, dss ? namedDirs : null, keys);
        var result = strict;
        result.AddRange(unlikely);
        // The commander's own samples are listed whatever the gates say.
        foreach (var i in locks)
            if (!result.Any(r => r.Species == i)) result.Add(new MatchRow { Species = i });
        return result;
    }
}
