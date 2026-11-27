using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>How much of what a prospector limpet found the asteroid holds.</summary>
public enum ProspectContent { Low, Medium, High }

/// <summary>One material of a prospected asteroid.</summary>
/// <param name="Symbol">Commodity symbol, lower case ("platinum").</param>
/// <param name="Percent">Its share of the asteroid, 0–100.</param>
public sealed record ProspectMaterial(string Symbol, string Name, double Percent);

/// <summary>What a prospector limpet said about one asteroid.</summary>
/// <param name="Motherlode">The core's commodity name when it is a motherlode (core) asteroid, else null.</param>
/// <param name="Remaining">How much of it is left, 0–100 (100 = untouched).</param>
public sealed record Prospect(
    DateTimeOffset Time, ProspectContent Content, string? Motherlode, string? MotherlodeSymbol,
    IReadOnlyList<ProspectMaterial> Materials, double Remaining);

/// <summary>
/// A planetary mining location: the body and the number the game's navigation panel shows for it ("Planetary Mining
/// Location 4"). <see cref="Location"/> is null when the game named none: the ship set down far from every location.
/// </summary>
public readonly record struct SiteKey(long SystemAddress, int BodyId, int? Location);

/// <summary>
/// One mining session: from the first prospector, collector, refined tonne or cracked core until you jump, dock, die
/// or stop for more than <see cref="MiningTracker.SessionGap"/>.
/// </summary>
public sealed class MiningSession
{
    public DateTimeOffset Start { get; init; }
    public DateTimeOffset LastActivity { get; internal set; }
    public string System { get; internal set; } = "";
    public long? SystemAddress { get; internal set; }

    /// <summary>Where you mined: the ring ("Sys 2 A Ring"), the belt, or the planet for Rhino mining.</summary>
    public string? Body { get; internal set; }

    /// <summary>The Rhino (SRV) did the refining: surface mining.</summary>
    public bool OnSurface { get; internal set; }

    public List<Prospect> Prospects { get; } = [];

    /// <summary>Tonnes refined by commodity symbol.</summary>
    public Dictionary<string, int> Refined { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The names the game gave the refined commodities, by symbol.</summary>
    public Dictionary<string, string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Cores cracked (AsteroidCracked).</summary>
    public int Cracked { get; internal set; }

    /// <summary>Limpets launched by kind ("Prospector", "Collection").</summary>
    public Dictionary<string, int> Limpets { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Motherlode asteroids found by core commodity name.</summary>
    public Dictionary<string, int> Motherlodes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The best share seen per material name, 0–100.</summary>
    public Dictionary<string, double> Best { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The planetary mining locations the Rhino refined at, in order.</summary>
    public List<SiteKey> Sites { get; } = [];

    public int TotalRefined => Refined.Values.Sum();
    public int Prospected => Prospects.Count;
    public int LimpetsUsed => Limpets.Values.Sum();

    public TimeSpan Duration => LastActivity - Start > TimeSpan.FromSeconds(1) ? LastActivity - Start : TimeSpan.FromSeconds(1);

    /// <summary>Refined tonnes per hour over the session.</summary>
    public double TonsPerHour => TotalRefined / Duration.TotalHours;

    public int Count(ProspectContent c) => Prospects.Count(p => p.Content == c);

    /// <summary>The name of a refined commodity.</summary>
    public string NameOf(string symbol) => Names.GetValueOrDefault(symbol) ?? CommodityCatalog.NameOf(symbol);
}

/// <summary>A ring hotspot signal: "Platinum × 2".</summary>
public sealed record HotspotSignal(string Symbol, string Name, int Count);

/// <summary>A ring (or belt cluster) you scanned with the DSS, and the hotspots it has.</summary>
/// <param name="RingClass">"Metal Rich", "Icy", "Rocky", "Metallic", when the parent's Scan said.</param>
/// <param name="Reserve">"Pristine", "Major", "Common", "Low", "Depleted", when the parent's Scan said.</param>
/// <param name="DistanceLs">From the arrival star, light seconds, when the parent's Scan said.</param>
public sealed record RingHotspots(
    string System, long? SystemAddress, string Ring, int? BodyId, IReadOnlyList<HotspotSignal> Signals, DateTimeOffset Time,
    string? RingClass, string? Reserve, double? DistanceLs)
{
    public int Total => Signals.Sum(s => s.Count);
}

/// <summary>A planetary mining location the Rhino refined at, from the journal (past runs included).</summary>
public sealed class SurfaceSite
{
    public SiteKey Key { get; init; }
    public string System { get; init; } = "";
    public string Body { get; init; } = "";

    /// <summary>Tonnes refined by commodity name (the mineral and its by-products, as the refinery named them).</summary>
    public Dictionary<string, int> Refined { get; } = new(StringComparer.OrdinalIgnoreCase);

    public DateTimeOffset First { get; internal set; }
    public DateTimeOffset Last { get; internal set; }

    /// <summary>Mining sessions that refined here.</summary>
    public int Visits { get; internal set; }

    /// <summary>Where the ship set down by it (Touchdown), oldest first.</summary>
    public List<(double Lat, double Lon)> Landings { get; } = [];

    internal DateTimeOffset Session { get; set; }

    public int Total => Refined.Values.Sum();

    /// <summary>The body's name without the system's: "1" for "Hyades Sector NC-V c2-15 1".</summary>
    public string ShortBody =>
        Body.StartsWith(System, StringComparison.OrdinalIgnoreCase) && Body.Length > System.Length ? Body[System.Length..].Trim() : Body;
}

/// <summary>
/// A deposit the Rhino refined at: where on the body, and what came out. The journal has no positions, so these are
/// taken live from Status.json and saved by the app; <see cref="MiningTracker.RestoreDeposits"/> puts them back.
/// </summary>
public sealed record Deposit(long SystemAddress, int BodyId, int? Location, double Lat, double Lon, double? RadiusM,
    IReadOnlyList<string> Commodities, DateTimeOffset Found);

/// <summary>Something worth an alert that just happened while mining.</summary>
public enum MiningNoticeKind { Motherlode, Prospect, HoldFull }

/// <param name="Prospect">The asteroid, for Motherlode and Prospect.</param>
/// <param name="Cargo">Tonnes in the hold, for HoldFull.</param>
public sealed record MiningNotice(MiningNoticeKind Kind, Prospect? Prospect, long Cargo, long Capacity, string? Where, DateTimeOffset Time);

/// <summary>A wanted asteroid: tell me when one has at least <see cref="MinPercent"/> of the commodity.</summary>
public sealed record ProspectTarget(string Symbol, double MinPercent);

/// <summary>
/// Follows mining from the journal: the live session and every earlier one (prospector results, refined tonnes, cores,
/// limpets), the ring hotspots you scanned, and Rhino surface mining at planetary mining locations. Feed it the whole
/// history, oldest first, then live lines (with where Status.json says you are, for deposits).
/// </summary>
/// <remarks>Not thread-safe; one thread at a time. Ported in spirit from Elite Nexus's mining model.</remarks>
public sealed class MiningTracker
{
    /// <summary>Activity this long after the last starts a new session.</summary>
    public static readonly TimeSpan SessionGap = TimeSpan.FromHours(1);

    /// <summary>Refines this close to a deposit on record count as that deposit (the rigs of one stand a little apart).</summary>
    public const double SpotRadiusM = 200;

    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "LoadGame", "Location", "FSDJump", "CarrierJump", "SupercruiseEntry", "SupercruiseExit", "ApproachBody", "LeaveBody",
        "Touchdown", "Liftoff", "Docked", "LaunchSRV", "DockSRV", "SRVDestroyed", "Died", "Embark", "Disembark",
        "ProspectedAsteroid", "MiningRefined", "AsteroidCracked", "LaunchDrone",
        "SAASignalsFound", "FSSBodySignals", "Scan", "Cargo", "Loadout",
    };

    private readonly List<MiningSession> _history = [];
    private readonly Dictionary<string, RingHotspots> _hotspots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string? Class, string? Reserve, double? Ls)> _rings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<SiteKey, SurfaceSite> _sites = [];
    private readonly Dictionary<(long, int), int> _locationCounts = [];
    private readonly List<Deposit> _deposits = [];
    private readonly List<MiningNotice> _notices = [];
    private readonly Dictionary<string, (double X, double Y, double Z)> _positions = new(StringComparer.OrdinalIgnoreCase);

    private string _system = "";
    private long? _systemAddress;
    private string? _body;
    private int? _bodyId;
    private bool _inSrv;
    private (SiteKey Key, (double Lat, double Lon)? Ship)? _here;
    private long _cargo;

    /// <summary>The session going on (or the last one, if nothing ended it; see <see cref="IsLive"/>).</summary>
    public MiningSession? Session { get; private set; }

    /// <summary>Earlier sessions, oldest first.</summary>
    public IReadOnlyList<MiningSession> History => _history;

    /// <summary>Every ring you scanned that has hotspots, newest scan last.</summary>
    public IReadOnlyCollection<RingHotspots> Hotspots => _hotspots.Values;

    /// <summary>The planetary mining locations the Rhino refined at.</summary>
    public IReadOnlyDictionary<SiteKey, SurfaceSite> Sites => _sites;

    /// <summary>Deposits recorded live (and restored from the app's saved list).</summary>
    public IReadOnlyList<Deposit> Deposits => _deposits;

    /// <summary>Goes up when a deposit is added or changed: time to save them.</summary>
    public int DepositsRevision { get; private set; }

    /// <summary>Wanted asteroids (the Mining page's targets); a prospect that meets one gives a notice.</summary>
    public IReadOnlyList<ProspectTarget> Targets { get; set; } = [];

    public string System => _system;
    public long? SystemAddress => _systemAddress;
    public (double X, double Y, double Z)? Position => _positions.TryGetValue(_system, out var p) ? p : null;

    /// <summary>Positions of the systems the journal has been in (for distances to hotspots).</summary>
    public IReadOnlyDictionary<string, (double X, double Y, double Z)> Positions => _positions;

    public long Cargo => _cargo;
    public long? CargoCapacity { get; private set; }

    /// <summary>The planetary mining location your ship is at (last Touchdown or Liftoff on this body), if any.</summary>
    public SiteKey? HereSite => _here?.Key;

    /// <summary>The body you are at or by (last approach, landing or arrival), and its id.</summary>
    public string? HereBody => _body;
    public int? HereBodyId => _bodyId;

    /// <summary>Where your ship set down (until it lifts off).</summary>
    public (double Lat, double Lon)? ShipAt => _here?.Ship;

    /// <summary>The session is going on: there was mining within <see cref="SessionGap"/> of <paramref name="now"/>.</summary>
    public bool IsLive(DateTimeOffset now) => Session is { } s && now - s.LastActivity < SessionGap;

    /// <summary>How many planetary mining locations the body has, from your FSS or DSS of it (0 = not known).</summary>
    public int MiningLocations(long systemAddress, int bodyId) => _locationCounts.GetValueOrDefault((systemAddress, bodyId));

    /// <summary>What happened since the last call that is worth telling. Read once; the list is emptied.</summary>
    public IReadOnlyList<MiningNotice> TakeNotices()
    {
        if (_notices.Count == 0) return [];
        var list = _notices.ToList();
        _notices.Clear();
        return list;
    }

    /// <summary>Puts back the deposits the app saved (positions are only known live).</summary>
    public void RestoreDeposits(IEnumerable<Deposit>? saved)
    {
        if (saved is null) return;
        foreach (var d in saved)
            if (d.Commodities is not null && !_deposits.Any(x => SameSpot(x, d.SystemAddress, d.BodyId, d.Lat, d.Lon, d.RadiusM)))
                _deposits.Add(d);
    }

    /// <summary>The session with the ones before it, newest first; the live one first when it is live.</summary>
    public IEnumerable<MiningSession> AllSessions()
    {
        if (Session is not null) yield return Session;
        for (var i = _history.Count - 1; i >= 0; i--) yield return _history[i];
    }

    /// <summary>Takes one journal event; true when it changed something. <paramref name="here"/>: Status.json, live only.</summary>
    public bool Observe(string eventName, DateTimeOffset ts, JsonElement e, SurfacePosition? here = null)
    {
        switch (eventName)
        {
            case "LoadGame":
                _inSrv = false;
                return false;
            case "Location":
                Arrive(e, jumped: false);
                _inSrv = Bool(e, "InSRV");
                if (Bool(e, "Docked")) EndSession();
                return true;
            case "FSDJump":
            case "CarrierJump":
                Arrive(e, jumped: true);
                EndSession();
                return true;
            case "SupercruiseEntry":
                _here = null;
                return false;
            case "SupercruiseExit":
                _body = Str(e, "Body") ?? _body;
                _bodyId = Int(e, "BodyID") ?? _bodyId;
                return false;
            case "ApproachBody":
                _body = Str(e, "Body") ?? _body;
                _bodyId = Int(e, "BodyID") ?? _bodyId;
                if (_here is { } h && (h.Key.SystemAddress != _systemAddress || h.Key.BodyId != _bodyId)) _here = null;
                return false;
            case "LeaveBody":
                _here = null;
                return false;
            case "Touchdown":
            case "Liftoff":
                Landing(e, eventName == "Touchdown");
                return false;
            case "Docked":
                EndSession();
                return true;
            case "LaunchSRV":
                _inSrv = true;
                return false;
            case "DockSRV":
            case "SRVDestroyed":
                _inSrv = false;
                return false;
            case "Embark":
                _inSrv = Bool(e, "SRV");
                return false;
            case "Disembark":
                _inSrv = false;
                return false;
            case "Died":
                _inSrv = false;
                EndSession();
                return true;
            case "ProspectedAsteroid":
                return Prospected(e, ts);
            case "MiningRefined":
                return Refined(e, ts, here);
            case "AsteroidCracked":
                var s = SessionAt(ts);
                s.Cracked++;
                if (Str(e, "Body") is { Length: > 0 } ring) s.Body = ring;
                return true;
            case "LaunchDrone":
                return Drone(e, ts);
            case "SAASignalsFound":
            case "FSSBodySignals":
                return Signals(e, ts);
            case "Scan":
                return Scan(e);
            case "Cargo":
                return CargoChanged(e, ts);
            case "Loadout":
                if (Long(e, "CargoCapacity") is { } cap) CargoCapacity = cap;
                return false;
        }
        return false;
    }

    // ---- Where you are ----------------------------------------------------------------------

    private void Arrive(JsonElement e, bool jumped)
    {
        if (Str(e, "StarSystem") is { Length: > 0 } sys) _system = sys;
        _systemAddress = Long(e, "SystemAddress") ?? _systemAddress;
        if (e.TryGetProperty("StarPos", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() == 3)
            _positions[_system] = (p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble());
        _body = Str(e, "Body");
        _bodyId = Int(e, "BodyID");
        if (jumped || _here is { } h && (h.Key.SystemAddress != _systemAddress || h.Key.BodyId != _bodyId)) _here = null;
    }

    private void Landing(JsonElement e, bool touchdown)
    {
        if (Long(e, "SystemAddress") is not { } address || Int(e, "BodyID") is not { } bodyId) return;
        _body = Str(e, "Body") ?? _body;
        _bodyId = bodyId;
        var key = new SiteKey(address, bodyId, LocationNumber(Str(e, "NearestDestination") ?? ""));
        (double, double)? ship = touchdown && Num(e, "Latitude") is { } lat && Num(e, "Longitude") is { } lon ? (lat, lon) : null;
        _here = (key, ship);
    }

    /// <summary>
    /// The number of a planetary mining location in a Touchdown or Liftoff NearestDestination:
    /// "$SAA_Unknown_Signal:#type=$PlanetaryMiningLocation_Name;:#index=4;" is location 4. Other signals, settlements
    /// and nothing at all are null. The symbol is the same in every game language.
    /// </summary>
    public static int? LocationNumber(string name)
    {
        if (!name.Contains("planetarymininglocation", StringComparison.OrdinalIgnoreCase)) return null;
        var at = name.IndexOf("#index=", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var rest = name[(at + 7)..];
        var digits = new string([.. rest.TakeWhile(char.IsAsciiDigit)]);
        return int.TryParse(digits, out var n) ? n : null;
    }

    // ---- Sessions ---------------------------------------------------------------------------

    private MiningSession SessionAt(DateTimeOffset ts)
    {
        if (Session is { } old && ts - old.LastActivity >= SessionGap) EndSession();
        Session ??= new MiningSession
        {
            Start = ts,
            System = _system,
            SystemAddress = _systemAddress,
            Body = _body is { } b && (b.EndsWith(" Ring", StringComparison.OrdinalIgnoreCase) || b.Contains(" Belt", StringComparison.OrdinalIgnoreCase)
                || _inSrv) ? b : null,
        };
        Session.LastActivity = ts;
        return Session;
    }

    /// <summary>Ends the session (jumped away, docked or died). An empty one (only limpets) is dropped.</summary>
    public void EndSession()
    {
        if (Session is { } s && (s.Prospected > 0 || s.TotalRefined > 0 || s.Cracked > 0)) _history.Add(s);
        Session = null;
    }

    private bool Prospected(JsonElement e, DateTimeOffset ts)
    {
        var s = SessionAt(ts);
        var materials = new List<ProspectMaterial>();
        foreach (var m in Items(e, "Materials"))
        {
            if (Str(m, "Name") is not { Length: > 0 } raw) continue;
            var symbol = Commodity.Symbol(raw);
            var name = Str(m, "Name_Localised") is { Length: > 0 } loc ? loc : CommodityCatalog.NameOf(symbol);
            var pct = Num(m, "Proportion") ?? 0;
            materials.Add(new ProspectMaterial(symbol, name, pct));
            if (pct > s.Best.GetValueOrDefault(name)) s.Best[name] = pct;
        }
        materials.Sort((a, b) => b.Percent.CompareTo(a.Percent));
        var content = (Str(e, "Content") ?? "").ToLowerInvariant() switch
        {
            var c when c.Contains("high") => ProspectContent.High,
            var c when c.Contains("medium") => ProspectContent.Medium,
            _ => ProspectContent.Low,
        };
        string? motherSymbol = Str(e, "MotherlodeMaterial") is { Length: > 0 } ml ? Commodity.Symbol(ml) : null;
        var mother = Str(e, "MotherlodeMaterial_Localised") is { Length: > 0 } mloc ? mloc
            : motherSymbol is not null ? CommodityCatalog.NameOf(motherSymbol) : null;
        if (mother is not null) s.Motherlodes[mother] = s.Motherlodes.GetValueOrDefault(mother) + 1;
        var p = new Prospect(ts, content, mother, motherSymbol, materials, Num(e, "Remaining") ?? 100);
        s.Prospects.Add(p);
        var where = s.Body ?? s.System;
        if (mother is not null) _notices.Add(new MiningNotice(MiningNoticeKind.Motherlode, p, 0, 0, where, ts));
        else if (Meets(p)) _notices.Add(new MiningNotice(MiningNoticeKind.Prospect, p, 0, 0, where, ts));
        return true;
    }

    /// <summary>The asteroid has at least as much of a wanted commodity as its target asks (untouched asteroids only).</summary>
    public bool Meets(Prospect p) =>
        p.Remaining >= 100 - 1e-6 && Targets.Any(t => p.Materials.Any(m => m.Symbol.Equals(t.Symbol, StringComparison.OrdinalIgnoreCase) && m.Percent >= t.MinPercent));

    private bool Refined(JsonElement e, DateTimeOffset ts, SurfacePosition? here)
    {
        if (Str(e, "Type") is not { Length: > 0 } raw) return false;
        var symbol = Commodity.Symbol(raw);
        var name = Str(e, "Type_Localised") is { Length: > 0 } loc ? loc : CommodityCatalog.NameOf(symbol);
        var s = SessionAt(ts);
        s.Refined[symbol] = s.Refined.GetValueOrDefault(symbol) + 1;
        s.Names[symbol] = name;
        if (_inSrv) Surface(s, name, ts, here);
        return true;
    }

    private void Surface(MiningSession s, string name, DateTimeOffset ts, SurfacePosition? fix)
    {
        if (_systemAddress is not { } address || _bodyId is not { } bodyId) return;
        s.OnSurface = true;
        s.Body ??= _body;
        var here = _here is { } h && h.Key.SystemAddress == address && h.Key.BodyId == bodyId ? h : ((SiteKey, (double, double)?)?)null;
        var key = here?.Item1 ?? new SiteKey(address, bodyId, null);
        if (!_sites.TryGetValue(key, out var site))
            _sites[key] = site = new SurfaceSite { Key = key, System = _system, Body = _body ?? "", First = ts };
        site.Refined[name] = site.Refined.GetValueOrDefault(name) + 1;
        site.Last = ts;
        if (site.Session != s.Start)
        {
            site.Session = s.Start;
            site.Visits++;
        }
        if (here?.Item2 is { } ship && (site.Landings.Count == 0 || site.Landings[^1] != ship)) site.Landings.Add(ship);
        if (!s.Sites.Contains(key)) s.Sites.Add(key);
        if (fix is not { PlanetRadius: > 0 } f) return;
        if (f.BodyName is { Length: > 0 } fb && _body is { Length: > 0 } && !fb.Equals(_body, StringComparison.OrdinalIgnoreCase)) return;
        var i = _deposits.FindIndex(d => SameSpot(d, address, bodyId, f.Latitude, f.Longitude, f.PlanetRadius));
        if (i < 0)
        {
            _deposits.Add(new Deposit(address, bodyId, key.Location, f.Latitude, f.Longitude, f.PlanetRadius, [name], ts));
            DepositsRevision++;
            return;
        }
        var d0 = _deposits[i];
        var changed = d0;
        if (!d0.Commodities.Contains(name, StringComparer.OrdinalIgnoreCase)) changed = changed with { Commodities = [.. d0.Commodities, name] };
        if (d0.Location is null && key.Location is not null) changed = changed with { Location = key.Location };
        if (changed == d0) return;
        _deposits[i] = changed;
        DepositsRevision++;
    }

    private static bool SameSpot(Deposit d, long address, int bodyId, double lat, double lon, double? radiusM) =>
        d.SystemAddress == address && d.BodyId == bodyId
        && (radiusM ?? d.RadiusM) is { } r
            ? Distance(d.Lat, d.Lon, lat, lon, r) <= SpotRadiusM
            : d.SystemAddress == address && d.BodyId == bodyId && Math.Abs(d.Lat - lat) < 1e-9 && Math.Abs(d.Lon - lon) < 1e-9;

    /// <summary>Great-circle distance in metres on a body of radius <paramref name="radiusM"/>.</summary>
    public static double Distance(double lat1, double lon1, double lat2, double lon2, double radiusM)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var h = Math.Pow(Math.Sin(Rad(lat2 - lat1) / 2), 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Pow(Math.Sin(Rad(lon2 - lon1) / 2), 2);
        return 2 * radiusM * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>Compass bearing from the first point to the second, 0–360°.</summary>
    public static double Bearing(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var (p1, p2, dl) = (Rad(lat1), Rad(lat2), Rad(lon2 - lon1));
        var y = Math.Sin(dl) * Math.Cos(p2);
        var x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    private bool Drone(JsonElement e, DateTimeOffset ts)
    {
        var kind = Str(e, "Type") ?? "";
        if (Session is { } s && ts - s.LastActivity < SessionGap)
        {
            s.Limpets[kind] = s.Limpets.GetValueOrDefault(kind) + 1;
            s.LastActivity = ts;
            return true;
        }
        if (kind is not ("Prospector" or "Collection")) return false;
        var n = SessionAt(ts);
        n.Limpets[kind] = n.Limpets.GetValueOrDefault(kind) + 1;
        return true;
    }

    private bool CargoChanged(JsonElement e, DateTimeOffset ts)
    {
        if (Str(e, "Vessel") is { } v && !v.Equals("Ship", StringComparison.OrdinalIgnoreCase)) return false;
        if (Long(e, "Count") is not { } count) return false;
        var before = _cargo;
        _cargo = count;
        if (CargoCapacity is { } cap and > 0 && before < cap && count >= cap && Session is { } s && ts - s.LastActivity < TimeSpan.FromMinutes(15))
            _notices.Add(new MiningNotice(MiningNoticeKind.HoldFull, null, count, cap, s.Body ?? s.System, ts));
        return before != count;
    }

    // ---- Hotspots and mining locations -------------------------------------------------------

    private bool Signals(JsonElement e, DateTimeOffset ts)
    {
        var body = Str(e, "BodyName") ?? "";
        var address = Long(e, "SystemAddress");
        var bodyId = Int(e, "BodyID");
        var hotspots = new List<HotspotSignal>();
        var changed = false;
        foreach (var s in Items(e, "Signals"))
        {
            var type = Str(s, "Type") ?? "";
            var count = Int(s, "Count") ?? 0;
            if (type.Contains("PlanetaryMiningLocation", StringComparison.OrdinalIgnoreCase))
            {
                if (address is { } a && bodyId is { } b && count > 0)
                {
                    _locationCounts[(a, b)] = count;
                    changed = true;
                }
                continue;
            }
            if (type.StartsWith('$') || count <= 0) continue; // $SAA_SignalType_Biological; and the like
            var symbol = Commodity.Symbol(type);
            var name = Str(s, "Type_Localised") is { Length: > 0 } loc ? loc : CommodityCatalog.NameOf(symbol);
            hotspots.Add(new HotspotSignal(symbol, name, count));
        }
        if (hotspots.Count == 0 || !IsRing(body)) return changed;
        var info = _rings.GetValueOrDefault(body);
        var system = SystemOf(body, address);
        _hotspots[body] = new RingHotspots(system, address, body, bodyId,
            [.. hotspots.OrderByDescending(h => h.Count).ThenBy(h => h.Name, StringComparer.OrdinalIgnoreCase)], ts,
            info.Class, info.Reserve, info.Ls);
        return true;
    }

    /// <summary>The DSS works only in the system you are in; a ring of another system (never seen) keeps its own name.</summary>
    private string SystemOf(string body, long? address) =>
        address is null || address == _systemAddress || body.StartsWith(_system, StringComparison.OrdinalIgnoreCase) ? _system : "";

    private static bool IsRing(string body) =>
        body.EndsWith(" Ring", StringComparison.OrdinalIgnoreCase) || body.Contains(" Belt", StringComparison.OrdinalIgnoreCase);

    private bool Scan(JsonElement e)
    {
        if (!e.TryGetProperty("Rings", out var rings) || rings.ValueKind != JsonValueKind.Array) return false;
        var reserve = Str(e, "ReserveLevel") is { Length: > 0 } r ? Reserve(r) : null;
        var ls = Num(e, "DistanceFromArrivalLS");
        var changed = false;
        foreach (var ring in rings.EnumerateArray())
        {
            if (Str(ring, "Name") is not { Length: > 0 } name) continue;
            var cls = Str(ring, "RingClass") is { Length: > 0 } c ? RingClass(c) : null;
            _rings[name] = (cls, reserve, ls);
            if (_hotspots.TryGetValue(name, out var h))
            {
                _hotspots[name] = h with { RingClass = cls ?? h.RingClass, Reserve = reserve ?? h.Reserve, DistanceLs = ls ?? h.DistanceLs };
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>"eRingClass_MetalRich" → "Metal Rich".</summary>
    public static string RingClass(string raw)
    {
        var s = raw.Replace("eRingClass_", "", StringComparison.OrdinalIgnoreCase);
        return s.ToLowerInvariant() switch
        {
            "metalrich" => "Metal Rich",
            "metalic" or "metallic" => "Metallic",
            "icy" => "Icy",
            "rocky" => "Rocky",
            _ => s,
        };
    }

    /// <summary>"PristineResources" → "Pristine".</summary>
    public static string Reserve(string raw) => raw.Replace("Resources", "", StringComparison.OrdinalIgnoreCase);

    // ---- JSON --------------------------------------------------------------------------------

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? (v.TryGetInt64(out var l) ? l : (long)Math.Round(v.GetDouble())) : null;

    private static int? Int(JsonElement e, string name) => Long(e, name) is { } l ? (int)Math.Clamp(l, int.MinValue, int.MaxValue) : null;
}
