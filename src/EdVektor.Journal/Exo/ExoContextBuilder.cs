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

namespace EdVektor.Journal.Exo;

/// <summary>One scanned body or star of the system (the journal Scan).</summary>
public sealed class SysRecord
{
    public int BodyId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Journal StarType for a star, null for a planet.</summary>
    public string? StarType { get; set; }
    public int? Subclass { get; set; }
    public string? Luminosity { get; set; }
    public double? StellarMass { get; set; }
    public double? RadiusM { get; set; }
    public double? SurfaceTemperatureK { get; set; }
    public double? AbsoluteMagnitude { get; set; }
    public double? DistanceLs { get; set; }
    public double? SemiMajorAxisM { get; set; }
    /// <summary>Parents, nearest first: ("Star" | "Planet" | "Null", id).</summary>
    public List<(string Kind, int Id)> Parents { get; set; } = [];
    public string? PlanetClass { get; set; }
}

/// <summary>The system as the context needs it.</summary>
public sealed class SystemInfo
{
    public string Name { get; set; } = "";
    public long? Address { get; set; }
    public double[]? Coords { get; set; }
    public List<SysRecord> Records { get; set; } = [];
    /// <summary>ScanBaryCentre: barycentre id → semi-major axis in metres.</summary>
    public Dictionary<int, double> Barycentres { get; set; } = [];
    /// <summary>The FSS found every body.</summary>
    public bool AllBodiesFound { get; set; }

    internal SysRecord? Get(int id) => Records.FirstOrDefault(r => r.BodyId == id);
    internal IEnumerable<SysRecord> Stars => Records.Where(r => !string.IsNullOrWhiteSpace(r.StarType));
}

/// <summary>
/// EDEXO's match context (speciesMatchContext.ts): what the rest of the system says about a body: the star it
/// orbits, the system's main star, the star that colours it (the brightest in its sky), how far it is from its star,
/// how much starlight falls on it, which other bodies the system holds.
/// </summary>
public static class ExoContextBuilder
{
    private const double SolarRadiusM = 695_700_000.0;
    private const double SunTemperatureK = 5772.0;
    private const double LsPerAu = Exo.AuM / Exo.LightSecondM;

    private static string? Clean(string? s) => s?.Trim() is { Length: > 0 } t ? t : null;

    /// <summary>EDEXO mainStarRecord: the star at 0 Ls (lowest id), else the lowest id.</summary>
    public static SysRecord? MainStar(SystemInfo sys)
    {
        SysRecord? zero = null, lowest = null;
        foreach (var r in sys.Stars)
        {
            if (lowest is null || r.BodyId < lowest.BodyId) lowest = r;
            if (r.DistanceLs == 0.0 && (zero is null || r.BodyId < zero.BodyId)) zero = r;
        }
        return zero ?? lowest;
    }

    private static List<int> StarParentIds(List<(string Kind, int Id)> parents) =>
        [.. parents.Where(p => p.Kind == "Star").Select(p => p.Id)];

    /// <summary>EDEXO resolveHostStarBodyId.</summary>
    private static int? HostStarId(SysRecord rec, SystemInfo sys)
    {
        var visited = new List<int>();
        var cur = rec;
        for (var i = 0; i < 24 && cur is not null; i++)
        {
            if (cur.Parents.Count == 0) break;
            var (kind, id) = cur.Parents[0];
            if (kind == "Star") return id;
            if (kind != "Planet" || visited.Contains(id)) break;
            visited.Add(id);
            cur = sys.Get(id);
        }
        var ids = StarParentIds(rec.Parents);
        return ids.Count > 0 ? ids[0] : null;
    }

    private static string StarLetters(SysRecord rec, string system)
    {
        var name = rec.Name.Trim();
        if (system.Length > 0 && name.StartsWith(system, StringComparison.OrdinalIgnoreCase)) name = name[system.Length..].Trim();
        var first = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return first.Length > 0 && first.All(char.IsAsciiLetterUpper) ? first : "";
    }

    /// <summary>EDEXO hostStarBodyIdsForExobiology.</summary>
    private static List<int> HostStarIds(SysRecord rec, SystemInfo sys)
    {
        var visited = new List<int>();
        var cur = rec;
        for (var i = 0; i < 24 && cur is not null; i++)
        {
            var sp = StarParentIds(cur.Parents);
            if (sp.Count > 0) return [sp[0]];
            if (cur.Parents.Count == 0) break;
            var (kind, id) = cur.Parents[0];
            if (kind != "Planet" || visited.Contains(id)) break;
            visited.Add(id);
            cur = sys.Get(id);
        }
        var wanted = StarLetters(rec, sys.Name);
        if (wanted.Length > 0)
        {
            var named = sys.Stars.Where(r => StarLetters(r, sys.Name) is { Length: 1 } l && wanted.Contains(l[0])).Select(r => r.BodyId).ToList();
            if (named.Count > 0) return named;
        }
        return [.. sys.Stars.Select(r => r.BodyId)];
    }

    private readonly record struct Node(bool IsStar, int Id);

    /// <summary>EDEXO StarTree: the stars and the barycentres they orbit, with masses, to place stars relative to each other.</summary>
    private sealed class StarTree
    {
        private readonly Dictionary<Node, List<Node>> _ancestry = [];
        private readonly Dictionary<Node, double> _mass = [];
        private readonly Dictionary<Node, List<Node>> _children = [];

        public StarTree(SystemInfo sys)
        {
            foreach (var r in sys.Stars)
            {
                var chain = r.Parents.Where(p => p.Kind is "Star" or "Null").Select(p => new Node(p.Kind == "Star", p.Id)).ToList();
                var me = new Node(true, r.BodyId);
                _ancestry[me] = [.. chain];
                double? m = r.StellarMass is > 0 ? r.StellarMass : null;
                var path = new List<Node> { me };
                path.AddRange(chain);
                for (var i = 0; i < path.Count; i++)
                {
                    var k = path[i];
                    if (m is { } mm) _mass[k] = _mass.GetValueOrDefault(k) + mm;
                    if (!k.IsStar && !_ancestry.ContainsKey(k)) _ancestry[k] = path[(i + 1)..];
                    if (i + 1 < path.Count)
                    {
                        if (!_children.TryGetValue(path[i + 1], out var e)) _children[path[i + 1]] = e = [];
                        if (!e.Contains(k)) e.Add(k);
                    }
                }
            }
        }

        public List<int> StarsIn(int bary) =>
            [.. _ancestry.Where(kv => kv.Key.IsStar && kv.Value.Contains(new Node(false, bary))).Select(kv => kv.Key.Id)];

        public bool IsStellarBarycentre(int id) => _ancestry.ContainsKey(new Node(false, id));

        private double? OffsetLs(SystemInfo sys, Node n, int depth)
        {
            if (n.IsStar)
                return sys.Get(n.Id)?.SemiMajorAxisM is > 0 and var s ? s / Exo.LightSecondM : null;
            if (sys.Barycentres.TryGetValue(n.Id, out var bs) && bs > 0) return bs / Exo.LightSecondM;
            if (depth > 4) return null;
            if (!_ancestry.TryGetValue(n, out var anc) || anc.Count == 0) return null;
            var parent = anc[0];
            var siblings = _children.TryGetValue(parent, out var ch) ? ch.Where(k => k != n).ToList() : [];
            if (siblings.Count != 1) return null;
            var other = siblings[0];
            if (OffsetLs(sys, other, depth + 1) is not { } a) return null;
            if (!_mass.TryGetValue(other, out var mOther) || mOther == 0) return null;
            if (!_mass.TryGetValue(n, out var mSelf) || mSelf == 0) return null;
            return a * mOther / mSelf;
        }

        public double? SeparationLs(SystemInfo sys, Node a, Node b)
        {
            var pathA = new List<Node> { a };
            pathA.AddRange(_ancestry.GetValueOrDefault(a) ?? []);
            var pathB = new List<Node> { b };
            pathB.AddRange(_ancestry.GetValueOrDefault(b) ?? []);
            var ia = pathA.FindIndex(pathB.Contains);
            if (ia < 0) return null;
            var ib = pathB.IndexOf(pathA[ia]);
            if (ib < 0) return null;
            var sum = 0.0;
            foreach (var n in pathA.Take(ia).Concat(pathB.Take(ib)))
            {
                if (OffsetLs(sys, n, 0) is not { } o) return null;
                sum += o;
            }
            return sum;
        }
    }

    private enum Reading { Brighter, Magnitude }

    private static double? StarLuminosity(SysRecord r, Reading reading)
    {
        var ty = r.StarType?.Trim();
        if (string.IsNullOrEmpty(ty)) return null;
        if (ty.Equals("H", StringComparison.OrdinalIgnoreCase) || ty.Equals("SupermassiveBlackHole", StringComparison.OrdinalIgnoreCase)
            || ty.Contains("blackhole", StringComparison.OrdinalIgnoreCase))
            return 0.0;
        double? fromSize = r.RadiusM is > 0 and var rad && r.SurfaceTemperatureK is > 0 and var t
            ? Math.Pow(rad / SolarRadiusM, 2) * Math.Pow(t / SunTemperatureK, 4)
            : null;
        double? fromMag = ty.Equals("N", StringComparison.OrdinalIgnoreCase) ? null
            : r.AbsoluteMagnitude is { } m && double.IsFinite(m) ? Math.Pow(10, -0.4 * (m - 4.83)) : null;
        return reading == Reading.Magnitude
            ? fromMag ?? fromSize
            : (fromSize, fromMag) switch
            {
                (null, var mm) => mm,
                ({ } s, null) => s,
                ({ } s, { } mm) => Math.Max(s, mm),
            };
    }

    private static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);

    /// <summary>(star type, flux) of every star that lights the body, or null when the geometry cannot be worked out.</summary>
    private static List<(string Type, double Flux)>? StarLight(SysRecord rec, SystemInfo sys, StarTree tree, Reading reading)
    {
        var chain = rec.Parents;
        var ai = chain.FindIndex(p => p.Kind == "Star");
        if (ai < 0) ai = chain.FindIndex(p => p.Kind == "Null" && tree.IsStellarBarycentre(p.Id));
        if (ai < 0) return null;
        var anchor = new Node(chain[ai].Kind == "Star", chain[ai].Id);
        double? orbitSma;
        if (ai == 0) orbitSma = rec.SemiMajorAxisM;
        else
        {
            var (k, id) = chain[ai - 1];
            orbitSma = k switch
            {
                "Planet" => sys.Get(id)?.SemiMajorAxisM,
                "Null" => sys.Barycentres.TryGetValue(id, out var v) ? v : null,
                _ => null,
            };
        }
        var arrivalId = MainStar(sys)?.BodyId;
        double? arrivalLs = rec.DistanceLs is { } dl && double.IsFinite(dl) ? dl : null;
        var members = anchor.IsStar ? [anchor.Id] : tree.StarsIn(anchor.Id);
        double? orbitLs = orbitSma is > 0 and var os ? os / Exo.LightSecondM : null;
        if (orbitLs is null && arrivalId is { } aid && members.Contains(aid)) orbitLs = arrivalLs;
        if (orbitLs is null && anchor.IsStar && arrivalLs is { } al && sys.Get(anchor.Id)?.DistanceLs is { } sa && double.IsFinite(sa))
        {
            var gap = Math.Abs(al - sa);
            if (gap > 0) orbitLs = gap;
        }
        if (orbitLs is not { } orbit) return null;
        if (members.Count == 0 || members.Any(id => sys.Get(id) is not { } r || StarLuminosity(r, reading) is null)) return null;
        var outList = new List<(string, double)>();
        var anchorSeen = false;
        var arrivalSeen = arrivalId is null;
        foreach (var r in sys.Records)
        {
            if (StarLuminosity(r, reading) is not { } l) continue;
            var id = r.BodyId;
            double? d = null;
            if (id == arrivalId && arrivalLs is not null && anchor != new Node(true, id))
                d = Math.Max(arrivalLs.Value, 1.0);
            else if (members.Contains(id))
            {
                var off = anchor.IsStar ? 0.0 : tree.SeparationLs(sys, new Node(true, id), anchor);
                d = Hypot(orbit, off ?? 0.0);
            }
            else
            {
                double? own = r.DistanceLs is > 0 ? r.DistanceLs : null;
                var sep = arrivalId is { } a && members.Contains(a) && own is not null ? own : tree.SeparationLs(sys, new Node(true, id), anchor);
                if (sep is null && own is { } o && arrivalLs is { } ar)
                {
                    sep = Hypot(o, ar);
                    d = sep;
                }
                if (d is null && sep is { } s) d = Hypot(s, orbit);
            }
            if (d is not { } dist || !(dist > 0)) continue;
            if (members.Contains(id)) anchorSeen = true;
            if (id == arrivalId) arrivalSeen = true;
            outList.Add(((r.StarType ?? "").Trim(), l / (dist * dist)));
        }
        return outList.Count == 0 || !anchorSeen || !arrivalSeen ? null : outList;
    }

    /// <summary>"Sys 3", "Sys A 2": a star sitting in a planet's slot of the designation (a brown dwarf orbiting another star).</summary>
    private static bool HasPlanetSlotDesignation(string name, string system)
    {
        var sys = system.Trim();
        var bn = name.Trim();
        if (sys.Length == 0 || bn.Equals(sys, StringComparison.OrdinalIgnoreCase)) return false;
        if (!bn.StartsWith(sys, StringComparison.OrdinalIgnoreCase)) return false;
        var tokens = bn[sys.Length..].Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (tokens.Count > 0 && tokens[0].All(char.IsAsciiLetterUpper)) tokens.RemoveAt(0);
        return tokens.Count == 1 && uint.TryParse(tokens[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1;
    }

    /// <summary>EDEXO colourStarTypeByDesignation.</summary>
    private static string? ColourStarByDesignation(SysRecord rec, SystemInfo sys)
    {
        if (HostStarId(rec, sys) is not { } hostId) return null;
        var host = sys.Get(hostId);
        var ht = Clean(host?.StarType);
        if (host is null || ht is null) return ht;
        var brown = "LTYlty".Contains(ht[0]);
        if (!brown || !HasPlanetSlotDesignation(host.Name, sys.Name)) return ht;
        var chain = StarParentIds(rec.Parents);
        var at = chain.IndexOf(hostId);
        var hostParents = StarParentIds(host.Parents);
        int? above = at >= 0 && at + 1 < chain.Count ? chain[at + 1] : hostParents.Count > 0 ? hostParents[0] : null;
        if (above is { } ab)
        {
            if (Clean(sys.Get(ab)?.StarType) is not { } t) return ht;
            if (t.Equals("H", StringComparison.OrdinalIgnoreCase) || t.Contains("blackhole", StringComparison.OrdinalIgnoreCase)) return ht;
            return t;
        }
        if (ht[0] is 'Y' or 'y') return Clean(MainStar(sys)?.StarType) ?? ht;
        return ht;
    }

    /// <summary>EDEXO starDistanceLs: how far the body is from its star.</summary>
    private static double? StarDistanceLs(SysRecord rec, SystemInfo sys)
    {
        double? arrivalLs = rec.DistanceLs is { } dl && double.IsFinite(dl) ? dl : null;
        var starIds = StarParentIds(rec.Parents);
        var mainId = MainStar(sys)?.BodyId;
        if (starIds.Count > 0 && starIds[0] == mainId && arrivalLs is not null) return arrivalLs;
        var chain = rec.Parents;
        double? SmaOf((string Kind, int Id)? orbiter) => orbiter switch
        {
            null => rec.SemiMajorAxisM,
            { Kind: "Planet" } o => sys.Get(o.Id)?.SemiMajorAxisM,
            { Kind: "Null" } o => sys.Barycentres.TryGetValue(o.Id, out var v) ? v : null,
            _ => null,
        };
        static bool Good(double? s) => s is { } v && double.IsFinite(v) && v > 0;
        var si = chain.FindIndex(p => p.Kind == "Star");
        if (si == 0)
        {
            if (Good(rec.SemiMajorAxisM)) return rec.SemiMajorAxisM!.Value / Exo.LightSecondM;
        }
        else if (si > 0)
        {
            var o = chain[si - 1];
            if (o.Kind is "Planet" or "Null" && SmaOf(o) is var s && Good(s)) return s!.Value / Exo.LightSecondM;
        }
        if (starIds.Count == 0)
        {
            var stellarBarys = new List<int>();
            foreach (var r in sys.Stars)
                if (r.Parents.Count > 0 && r.Parents[0].Kind == "Null") stellarBarys.Add(r.Parents[0].Id);
            var holdsArrival = mainId is { } a && sys.Get(a) is { } mr ? mr.Parents.Where(p => p.Kind == "Null").Select(p => p.Id).ToList() : [];
            var gi = chain.FindIndex(p => p.Kind == "Null" && stellarBarys.Contains(p.Id));
            if (gi < 0) return arrivalLs;
            if (holdsArrival.Contains(chain[gi].Id)) return arrivalLs;
            var sma = SmaOf(gi == 0 ? null : chain[gi - 1]);
            return Good(sma) ? sma!.Value / Exo.LightSecondM : null;
        }
        return null;
    }

    private static bool OrbitsAStar(List<(string Kind, int Id)> parents)
    {
        if (parents.Count == 0) return false;
        foreach (var (k, _) in parents)
        {
            if (k == "Planet") return false;
            if (k == "Star") return true;
        }
        return parents.All(p => p.Kind == "Null");
    }

    /// <summary>EDEXO buildSpeciesMatchContextFromRecords for one body of the system.</summary>
    public static ExoContext Build(ExoDb db, SystemInfo sys, int bodyId, IEnumerable<string> signalHints)
    {
        var ctx = new ExoContext { SystemAddress = sys.Address, SystemCoords = sys.Coords, SystemBodyListComplete = sys.AllBodiesFound };
        if (sys.Coords is { Length: >= 3 } c && db.RegionIndex(c[0], c[2]) is { } ri && db.RegionName(ri) is not null) ctx.RegionIndex = ri;
        var rec = sys.Get(bodyId);
        if (rec is not null)
        {
            if (HostStarId(rec, sys) is { } hid && sys.Get(hid) is { } star)
            {
                ctx.HostStarType = Clean(star.StarType);
                ctx.HostStarSubclass = star.Subclass;
                ctx.HostStarLuminosity = Clean(star.Luminosity);
            }
            foreach (var t in HostStarIds(rec, sys).Select(id => sys.Get(id)?.StarType))
            {
                if (ExoText.HostStarClassKey(t) is { } k && !ctx.HostStarClasses.Contains(k)) ctx.HostStarClasses.Add(k);
                if (Clean(t) is { } tt && !ctx.ColourCandidateStarTypes.Contains(tt)) ctx.ColourCandidateStarTypes.Add(tt);
            }
            ctx.OrbitDistanceLs = StarDistanceLs(rec, sys);
            if (rec.Parents.Count > 0)
            {
                ctx.OrbitsAStar = OrbitsAStar(rec.Parents);
                ctx.ParentKind = rec.Parents[0].Kind;
            }
        }
        foreach (var h in signalHints)
        {
            var t = h.Trim().ToLowerInvariant();
            if (t.Length > 0 && !ctx.SignalHints.Contains(t)) ctx.SignalHints.Add(t);
        }
        if (MainStar(sys) is { } m)
        {
            ctx.MainStarClass = ExoText.HostStarClassKey(m.StarType);
            ctx.MainStarType = Clean(m.StarType);
            ctx.MainStarLuminosity = Clean(m.Luminosity);
            ctx.MainStarIsArrival = m.DistanceLs == 0.0;
        }
        ctx.SystemStars = [.. sys.Stars.Select(r => ((r.StarType ?? "").Trim(), Clean(r.Luminosity)))];
        ctx.Stars = [.. sys.Stars.Select(r => new StarInfo
        {
            BodyId = r.BodyId, StarType = r.StarType ?? "", Luminosity = r.Luminosity, Subclass = r.Subclass, DistanceLs = r.DistanceLs,
        })];
        if (rec is not null)
        {
            var tree = new StarTree(sys);
            string? brightest = null;
            if (StarLight(rec, sys, tree, Reading.Brighter) is { } lit)
            {
                var best = double.NegativeInfinity;
                foreach (var (type, flux) in lit)
                    if (flux > 0 && flux >= best) { best = flux; brightest = type; }
            }
            ctx.ColourStarType = brightest ?? ColourStarByDesignation(rec, sys);
            if (ctx.ColourStarType is { } cs && ExoText.HostStarClassKey(cs) is { } key) ctx.HostStarClasses = [key];
            if (StarLight(rec, sys, tree, Reading.Magnitude) is { } lit2 && lit2.Sum(x => x.Flux) is var sum && sum > 0)
                ctx.StellarIrradiance = sum * LsPerAu * LsPerAu;
        }
        var classes = new List<string>();
        foreach (var r in sys.Records)
        {
            if (r.BodyId == bodyId) continue;
            if (Clean(r.PlanetClass) is { } pc && !classes.Contains(pc)) classes.Add(pc);
        }
        ctx.SystemBodyClasses = classes;
        return ctx;
    }
}
