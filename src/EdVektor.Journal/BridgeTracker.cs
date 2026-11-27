using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>Where you are, put the way the game would say it.</summary>
public enum Situation { Unknown, Docked, OnFoot, InSrv, Landed, Supercruise, NormalSpace }

/// <summary>The station you are docked at.</summary>
/// <param name="Services">The journal's service keys ("shipyard", "outfitting", "exploration"…).</param>
public sealed record DockedStation(string Name, string Type, string? Economy, string? Faction, double? DistanceLs,
    int? PadsSmall, int? PadsMedium, int? PadsLarge, IReadOnlyList<string> Services)
{
    public bool Has(string service) => Services.Contains(service, StringComparer.OrdinalIgnoreCase);
    public bool IsCarrier => Type.Equals("FleetCarrier", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A system you jumped to in a session.</summary>
public sealed class SessionVisit(DateTimeOffset time, string system, string? starClass, double jumpLy)
{
    public DateTimeOffset Time { get; } = time;
    public string System { get; } = system;
    public string? StarClass { get; } = starClass;
    public double JumpLy { get; } = jumpLy;
    public int Scanned { get; internal set; }
    public int FirstDiscoveries { get; internal set; }
}

/// <summary>A body worth a mention, found in a session: what it would pay once mapped (estimate).</summary>
public sealed record SessionFind(DateTimeOffset Time, string Body, string Type, bool IsStar, bool Terraformable, bool FirstDiscovery, long Value);

/// <summary>A species analysed in a session.</summary>
public sealed record SessionOrganic(DateTimeOffset Time, string Species, string? Body, long Value);

/// <summary>The details of a session: kept for the latest session only (older ones keep their totals).</summary>
public sealed class SessionDetails
{
    internal readonly List<SessionVisit> VisitList = [];
    internal readonly List<SessionFind> FindList = [];
    internal readonly List<SessionOrganic> OrganicList = [];

    public IReadOnlyList<SessionVisit> Visits => VisitList;
    /// <summary>The most valuable bodies scanned, best first.</summary>
    public IReadOnlyList<SessionFind> Finds => FindList;
    public IReadOnlyList<SessionOrganic> Organics => OrganicList;
    public int CodexNew { get; internal set; }
    public double FuelScooped { get; internal set; }
    public int StarsScanned { get; internal set; }
    public int PlanetsScanned { get; internal set; }
    /// <summary>Earth-like, water and ammonia worlds scanned.</summary>
    public int Worlds { get; internal set; }
    public int Terraformables { get; internal set; }
    public long ScanValue { get; internal set; }
    public double? FarthestFromSol { get; internal set; }
    public string? Died { get; internal set; }

    /// <summary>Keep this many finds.</summary>
    public const int MaxFinds = 12;
}

/// <summary>One play session: from a LoadGame to the game's Shutdown (or the next LoadGame).</summary>
public sealed class PlaySession
{
    internal HashSet<string>? Bodies = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Systems, finds and species of this session; null for all but the latest session.</summary>
    public SessionDetails? Details { get; internal set; } = new();

    public DateTimeOffset Start { get; internal set; }
    /// <summary>The last event of the session.</summary>
    public DateTimeOffset End { get; internal set; }
    /// <summary>The game said Shutdown, or a later session began.</summary>
    public bool Closed { get; internal set; }
    public string? Commander { get; internal set; }
    public string? Ship { get; internal set; }
    public string? Mode { get; internal set; }
    public string? StartSystem { get; internal set; }
    public string? EndSystem { get; internal set; }
    public long? StartCredits { get; internal set; }
    /// <summary>The balance at the next LoadGame; null for the session still going (the live balance tells it).</summary>
    public long? EndCredits { get; internal set; }

    public int Jumps { get; internal set; }
    public double DistanceLy { get; internal set; }
    public int BodiesScanned { get; internal set; }
    public int FirstDiscoveries { get; internal set; }
    public int BodiesMapped { get; internal set; }
    public int OrganicsAnalysed { get; internal set; }
    public int MissionsCompleted { get; internal set; }
    public int Deaths { get; internal set; }

    /// <summary>Paid out for cartographic data (incl. bonuses).</summary>
    public long ExplorationEarned { get; internal set; }
    /// <summary>Paid out for exobiology (incl. first footfall bonuses).</summary>
    public long ExobiologyEarned { get; internal set; }
    /// <summary>Mission rewards, bounties, combat bonds and other vouchers.</summary>
    public long MissionsEarned { get; internal set; }
    /// <summary>Profit on what you sold at markets (sale minus what you paid).</summary>
    public long TradeProfit { get; internal set; }

    public long Earned => ExplorationEarned + ExobiologyEarned + MissionsEarned + TradeProfit;
    public TimeSpan Duration => End - Start;
}

/// <summary>
/// Cockpit › Bridge: the commander (ranks, mode, squadron, engineers), exactly where you are (docked, landed, supercruise…),
/// the ship's fuel and cargo from the journal, and every play session with what you did in it.
/// </summary>
/// <remarks>Not thread-safe: replay the history in the background, then hand it to the UI thread.</remarks>
public sealed class BridgeTracker
{
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "Commander", "LoadGame", "Rank", "Progress", "Promotion", "SquadronStartup", "JoinedSquadron", "LeftSquadron",
        "DisbandedSquadron", "KickedFromSquadron", "EngineerProgress",
        "Location", "FSDJump", "CarrierJump", "Docked", "Undocked", "ApproachBody", "LeaveBody", "SupercruiseEntry",
        "SupercruiseExit", "Touchdown", "Liftoff", "Disembark", "Embark", "LaunchSRV", "DockSRV", "Shutdown", "Died",
        "Scan", "SAAScanComplete", "ScanOrganic", "MissionCompleted", "SellExplorationData", "MultiSellExplorationData",
        "SellOrganicData", "RedeemVoucher", "MarketSell", "FuelScoop", "RefuelAll", "RefuelPartial", "Cargo", "Loadout", "CodexEntry", "StartJump",
    };

    /// <summary>Keep this many sessions (years of play stay small).</summary>
    public const int MaxSessions = 2000;

    private readonly int[] _rank = new int[Ranks.All.Count];
    private readonly int[] _progress = new int[Ranks.All.Count];
    private readonly Dictionary<string, string> _engineers = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PlaySession> _sessions = [];

    private bool _docked, _supercruise, _landed, _onFoot, _inSrv;
    // The ship you last flew (Loadout), for sessions loaded in an SRV or on foot.
    private string? _ship;
    // The star class of the system you are jumping to (StartJump says it; FSDJump does not).
    private string? _nextStar;

    // ---- Commander ----------------------------------------------------------------------------

    public string? Commander { get; private set; }
    /// <summary>"Open", "Solo" or "Group"; null before the first LoadGame.</summary>
    public string? GameMode { get; private set; }
    /// <summary>The private group's name in Group mode.</summary>
    public string? Group { get; private set; }
    public bool Odyssey { get; private set; }
    /// <summary>The game said Shutdown and has not loaded a commander since.</summary>
    public bool GameClosed { get; private set; }
    public bool HasRanks { get; private set; }
    public string? Squadron { get; private set; }
    public string? SquadronRank { get; private set; }

    public int Rank(RankKind kind) => _rank[(int)kind];
    /// <summary>Percent (0–100) to the next rank.</summary>
    public int Progress(RankKind kind) => _progress[(int)kind];

    public int EngineersUnlocked => _engineers.Values.Count(p => p.Equals("Unlocked", StringComparison.OrdinalIgnoreCase));
    public int EngineersKnown => _engineers.Count;

    // ---- Where you are ------------------------------------------------------------------------

    public string? System { get; private set; }
    public long? SystemAddress { get; private set; }
    public (double X, double Y, double Z)? Position { get; private set; }
    /// <summary>The body you are at or near; null in open space.</summary>
    public string? Body { get; private set; }
    public DockedStation? Station { get; private set; }
    public DateTimeOffset? Arrived { get; private set; }

    public Situation Situation =>
        System is null ? Situation.Unknown
        : _docked && Station is not null ? Situation.Docked
        : _onFoot ? Situation.OnFoot
        : _inSrv ? Situation.InSrv
        : _landed ? Situation.Landed
        : _supercruise ? Situation.Supercruise
        : Situation.NormalSpace;

    /// <summary>"Docked at Jameson Memorial", "Landed on Sol 3", "In supercruise near Sol A 1"…</summary>
    public string SituationText => Situation switch
    {
        Situation.Docked => $"Docked at {Station!.Name}",
        Situation.OnFoot => Station is not null && _docked ? $"On foot at {Station.Name}" : Body is { } b ? $"On foot on {b}" : "On foot",
        Situation.InSrv => Body is { } b ? $"In the SRV on {b}" : "In the SRV",
        Situation.Landed => Body is { } b ? $"Landed on {b}" : "Landed",
        Situation.Supercruise => Body is { } b ? $"In supercruise near {b}" : "In supercruise",
        Situation.NormalSpace => Body is { } b ? $"Near {b}" : "In normal space",
        _ => "Not known yet",
    };

    // ---- Ship (journal fallback; Status.json is fresher while the game runs) -------------------

    public double? Fuel { get; private set; }
    public int? Cargo { get; private set; }

    // ---- Sessions -----------------------------------------------------------------------------

    /// <summary>Every play session, oldest first.</summary>
    public IReadOnlyList<PlaySession> Sessions => _sessions;

    /// <summary>The session going on now (or the last one, if the game was closed).</summary>
    public PlaySession? LastSession => _sessions.Count > 0 ? _sessions[^1] : null;

    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        var s = _sessions.Count > 0 && !_sessions[^1].Closed ? _sessions[^1] : null;
        if (s is not null && !IsStartup(eventName)) s.End = timestamp;

        switch (eventName)
        {
            case "Commander":
                Commander = Str(e, "Name") ?? Commander;
                return true;
            case "LoadGame":
                StartSession(timestamp, e);
                return true;
            case "Shutdown":
                // Where you were stays: the game puts you back there next time.
                if (s is not null) s.Closed = true;
                GameClosed = true;
                return true;

            // ---- Commander ----
            case "Rank":
                HasRanks = true;
                foreach (var k in Ranks.All)
                    if (Int(e, k.JournalKey()) is { } r) _rank[(int)k] = r;
                return true;
            case "Progress":
                foreach (var k in Ranks.All)
                    if (Int(e, k.JournalKey()) is { } p) _progress[(int)k] = Math.Clamp(p, 0, 100);
                return true;
            case "Promotion":
                foreach (var k in Ranks.All)
                    if (Int(e, k.JournalKey()) is { } r)
                    {
                        HasRanks = true;
                        _rank[(int)k] = r;
                        _progress[(int)k] = 0;
                    }
                return true;
            case "SquadronStartup" or "JoinedSquadron":
                Squadron = Str(e, "SquadronName") ?? Squadron;
                SquadronRank = Str(e, "CurrentRankName_Localised") ?? Str(e, "CurrentRankName") ?? SquadronRank;
                return true;
            case "LeftSquadron" or "DisbandedSquadron" or "KickedFromSquadron":
                Squadron = null;
                SquadronRank = null;
                return true;
            case "EngineerProgress":
                if (e.TryGetProperty("Engineers", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    foreach (var en in list.EnumerateArray())
                        if (Str(en, "Engineer") is { } name && Str(en, "Progress") is { } prog) _engineers[name] = prog;
                }
                else if (Str(e, "Engineer") is { } one && Str(e, "Progress") is { } p1)
                {
                    _engineers[one] = p1;
                }
                return true;

            // ---- Where you are ----
            case "Location":
                Arrive(e, timestamp, s, jump: false);
                _docked = Bool(e, "Docked") == true;
                _onFoot = Bool(e, "OnFoot") == true;
                _inSrv = Bool(e, "InSRV") == true;
                _landed = !_docked && !_onFoot && !_inSrv && Bool(e, "Taxi") != true && e.TryGetProperty("Latitude", out _);
                _supercruise = false;
                Body = Str(e, "Body") is { Length: > 0 } body && Str(e, "BodyType") != "Null" ? body : null;
                Station = _docked ? StationFrom(e) : null;
                return true;
            case "FSDJump" or "CarrierJump":
                Arrive(e, timestamp, s, jump: eventName == "FSDJump");
                if (eventName == "FSDJump")
                {
                    _docked = _landed = _onFoot = _inSrv = false;
                    _supercruise = true;
                    Station = null;
                    Body = null;
                    if (Double(e, "FuelLevel") is { } fuel) Fuel = fuel;
                }
                else
                {
                    // You ride along on a carrier: still docked there (or wherever you were on it).
                    _docked = Bool(e, "Docked") == true;
                    Body = Str(e, "Body") is { Length: > 0 } cb && Str(e, "BodyType") != "Null" ? cb : null;
                }
                return true;
            case "Docked":
                _docked = true;
                _supercruise = _landed = false;
                Station = StationFrom(e);
                return true;
            case "Undocked":
                _docked = false;
                Station = null;
                return true;
            case "ApproachBody":
                Body = Str(e, "Body") ?? Body;
                return true;
            case "LeaveBody":
                Body = null;
                return true;
            case "SupercruiseEntry":
                _supercruise = true;
                _docked = _landed = false;
                Station = null;
                return true;
            case "SupercruiseExit":
                _supercruise = false;
                Body = Str(e, "Body") is { Length: > 0 } near && Str(e, "BodyType") is not ("Null" or "Station") ? near : Body;
                return true;
            case "Touchdown":
                if (Bool(e, "PlayerControlled") == false) return false; // the ship landing on its own after you left it
                _landed = true;
                Body = Str(e, "Body") ?? Body;
                return true;
            case "Liftoff":
                if (Bool(e, "PlayerControlled") == false) return false;
                _landed = false;
                return true;
            case "Disembark":
                _onFoot = true;
                _inSrv = false;
                Body = Str(e, "Body") ?? Body;
                return true;
            case "Embark":
                _onFoot = false;
                _inSrv = Bool(e, "SRV") == true;
                return true;
            case "LaunchSRV":
                _inSrv = true;
                return true;
            case "DockSRV":
                _inSrv = false;
                return true;

            // ---- Ship ----
            case "Loadout":
                if (!IsShip(Str(e, "Ship"))) return false;
                _ship = ShipTitle(Str(e, "ShipName"), Str(e, "Ship"));
                if (s is not null && s.Ship is null) s.Ship = _ship;
                return true;
            case "FuelScoop":
                if (Double(e, "Total") is { } total) Fuel = total;
                if (s?.Details is { } sd) sd.FuelScooped += Double(e, "Scooped") ?? 0;
                return true;
            case "RefuelAll" or "RefuelPartial":
                if (Double(e, "Amount") is { } amount && Fuel is { } f) Fuel = f + amount;
                return true;
            case "Cargo":
                if (Str(e, "Vessel") is null or "Ship" && Int(e, "Count") is { } count) Cargo = count;
                return true;

            // ---- Session work ----
            case "Died":
                if (s is not null) s.Deaths++;
                if (s?.Details is { } dd) dd.Died = Str(e, "KillerName_Localised") ?? Str(e, "KillerName") ?? "Died";
                _docked = _landed = _onFoot = _inSrv = _supercruise = false;
                Station = null;
                return s is not null;
            case "Scan":
                if (s?.Bodies is null || Str(e, "ScanType") == "NavBeaconDetail") return false;
                if (Str(e, "StarType") is null && Str(e, "PlanetClass") is null) return false;
                if (Str(e, "BodyName") is not { } bodyName || !s.Bodies.Add(bodyName)) return false;
                s.BodiesScanned++;
                var first = Bool(e, "WasDiscovered") == false;
                if (first) s.FirstDiscoveries++;
                if (s.Details is { } det) Detail(det, e, timestamp, bodyName, first);
                return true;
            case "StartJump":
                _nextStar = Str(e, "JumpType") == "Hyperspace" ? Str(e, "StarClass") : null;
                return false;
            case "CodexEntry":
                if (s?.Details is null || Bool(e, "IsNewEntry") != true) return false;
                s.Details.CodexNew++;
                return true;
            case "SAAScanComplete":
                if (s is null) return false;
                s.BodiesMapped++;
                return true;
            case "ScanOrganic":
                if (s is null || Str(e, "ScanType") != "Analyse") return false;
                s.OrganicsAnalysed++;
                var species = Str(e, "Species_Localised") ?? Str(e, "Species") ?? "?";
                s.Details?.OrganicList.Add(new SessionOrganic(timestamp, species, Body, ExobiologyValue.Of(species) ?? 0));
                return true;
            case "MissionCompleted":
                if (s is null) return false;
                s.MissionsCompleted++;
                s.MissionsEarned += Long(e, "Reward") ?? 0;
                return true;
            case "RedeemVoucher":
                if (s is null) return false;
                s.MissionsEarned += Long(e, "Amount") ?? 0;
                return true;
            case "SellExplorationData" or "MultiSellExplorationData":
                if (s is null) return false;
                s.ExplorationEarned += Long(e, "TotalEarnings") ?? 0;
                return true;
            case "SellOrganicData":
                if (s is null) return false;
                if (e.TryGetProperty("BioData", out var bio) && bio.ValueKind == JsonValueKind.Array)
                    foreach (var b in bio.EnumerateArray())
                        s.ExobiologyEarned += (Long(b, "Value") ?? 0) + (Long(b, "Bonus") ?? 0);
                return true;
            case "MarketSell":
                if (s is null) return false;
                var paid = (Long(e, "AvgPricePaid") ?? 0) * (Long(e, "Count") ?? 0);
                if (Bool(e, "StolenGoods") != true && paid > 0) s.TradeProfit += (Long(e, "TotalSale") ?? 0) - paid;
                return true;
        }
        return false;
    }

    /// <summary>
    /// A LoadGame starts the next session: the last one ended with its own last line (the game may have crashed). Commander,
    /// Rank, Progress… come just before it, at the top of the new journal file, so they do not count as the old session's.
    /// </summary>
    private static bool IsStartup(string eventName) =>
        eventName is "Fileheader" or "LoadGame" or "Commander" or "Rank" or "Progress" or "EngineerProgress" or "SquadronStartup"
            or "Materials" or "Reputation" or "Statistics";

    /// <summary>
    /// Any journal line, also one this tracker does not read: the session going on lasts at least until then.
    /// Call it in order with <see cref="Observe"/> (live), or use <see cref="ApplyEnds"/> after a history.
    /// </summary>
    public void Seen(DateTimeOffset timestamp, string eventName)
    {
        if (_sessions.Count > 0 && !_sessions[^1].Closed && !IsStartup(eventName) && timestamp > _sessions[^1].End)
            _sessions[^1].End = timestamp;
    }

    /// <summary>
    /// After reading a history: each session lasts until its last journal line of any kind (scanning, flying and
    /// other lines this tracker does not read), not only its last line read here.
    /// </summary>
    public void ApplyEnds(IEnumerable<(DateTimeOffset Timestamp, string Event)> lines)
    {
        var ends = new List<DateTimeOffset?>();
        var open = false;
        foreach (var (time, ev) in lines)
        {
            if (ev == "LoadGame") { ends.Add(null); open = true; continue; }
            if (!open || IsStartup(ev)) continue;
            ends[^1] = time;
            if (ev == "Shutdown") open = false;
        }
        var offset = ends.Count - _sessions.Count;
        for (var i = 0; i < _sessions.Count; i++)
            if (i + offset >= 0 && ends[i + offset] is { } end && end > _sessions[i].End) _sessions[i].End = end;
    }

    private void StartSession(DateTimeOffset timestamp, JsonElement e)
    {
        var credits = Long(e, "Credits");
        if (_sessions.Count > 0)
        {
            var last = _sessions[^1];
            last.Closed = true;
            last.Bodies = null;
            // The same commander's balance now is what the last session ended with.
            if (last.Commander == (Str(e, "Commander") ?? Commander)) last.EndCredits ??= credits;
        }
        foreach (var old in _sessions)
        {
            old.Bodies = null;
            old.Details = null;
        }

        Commander = Str(e, "Commander") ?? Commander;
        GameClosed = false;
        GameMode = Str(e, "GameMode") ?? GameMode;
        Group = Str(e, "Group") is { Length: > 0 } g ? g : null;
        Odyssey = Bool(e, "Odyssey") == true;
        if (Double(e, "FuelLevel") is { } fuel) Fuel = fuel;
        if (IsShip(Str(e, "Ship"))) _ship = ShipTitle(Str(e, "ShipName"), Str(e, "Ship"));

        _sessions.Add(new PlaySession
        {
            Start = timestamp,
            End = timestamp,
            Commander = Commander,
            Ship = _ship,
            Mode = GameMode == "Group" && Group is not null ? $"Group · {Group}" : GameMode,
            StartSystem = System,
            EndSystem = System,
            StartCredits = credits,
        });
        if (_sessions.Count > MaxSessions) _sessions.RemoveAt(0);
    }

    private void Detail(SessionDetails d, JsonElement e, DateTimeOffset time, string body, bool first)
    {
        var star = Str(e, "StarType");
        var planet = Str(e, "PlanetClass");
        var tf = Str(e, "TerraformState") is "Terraformable" or "Terraforming" or "Terraformed";
        long value;
        if (star is not null)
        {
            d.StarsScanned++;
            value = ExplorationValue.Star(star, Double(e, "StellarMass") ?? 0, first);
        }
        else
        {
            d.PlanetsScanned++;
            if (planet is "Earthlike body" or "Water world" or "Ammonia world") d.Worlds++;
            if (tf) d.Terraformables++;
            // What it pays once mapped: that is what makes a body worth a mention.
            value = ExplorationValue.Planet(planet!, tf, Double(e, "MassEM") ?? 0, first, mapped: true,
                firstMapped: first || Bool(e, "WasMapped") == false, efficient: true);
        }
        d.ScanValue += value;
        if (d.VisitList.Count > 0 && d.VisitList[^1].System == System)
        {
            d.VisitList[^1].Scanned++;
            if (first) d.VisitList[^1].FirstDiscoveries++;
        }
        var find = new SessionFind(time, body, star is not null ? StarName(star) : planet!, star is not null, tf, first, value);
        var at = d.FindList.FindIndex(f => f.Value < value);
        if (at < 0) { if (d.FindList.Count < SessionDetails.MaxFinds) d.FindList.Add(find); }
        else
        {
            d.FindList.Insert(at, find);
            if (d.FindList.Count > SessionDetails.MaxFinds) d.FindList.RemoveAt(d.FindList.Count - 1);
        }
    }

    private static string StarName(string type) => type switch
    {
        "N" => "Neutron star",
        "H" => "Black hole",
        "SupermassiveBlackHole" => "Supermassive black hole",
        _ when type.StartsWith('D') => "White dwarf (" + type + ")",
        _ when type.StartsWith("W", StringComparison.Ordinal) => "Wolf-Rayet (" + type + ")",
        _ => type.Replace('_', ' ') + " star",
    };

    /// <summary>SRVs, fighters, suits and the Apex taxi are not ships: LoadGame names them when you load in one.</summary>
    private static bool IsShip(string? symbol) =>
        symbol is { Length: > 0 } t
        && !(t.Contains("suit", StringComparison.OrdinalIgnoreCase) || t.Contains("buggy", StringComparison.OrdinalIgnoreCase)
            || t.Contains("srv", StringComparison.OrdinalIgnoreCase) || t.Contains("fighter", StringComparison.OrdinalIgnoreCase)
            || t.Equals("lander01", StringComparison.OrdinalIgnoreCase) || t.Contains("taxi", StringComparison.OrdinalIgnoreCase));

    private static string? ShipTitle(string? name, string? type) =>
        name is { Length: > 0 } ? name : type is { Length: > 0 } ? Fleet.ShipCatalog.NameOf(type) is { Length: > 0 } known ? known : type : null;

    private void Arrive(JsonElement e, DateTimeOffset timestamp, PlaySession? s, bool jump)
    {
        var name = Str(e, "StarSystem");
        if (name is not null && name != System || jump) Arrived = timestamp;
        System = name ?? System;
        SystemAddress = Long(e, "SystemAddress") ?? SystemAddress;
        if (e.TryGetProperty("StarPos", out var pos) && pos.ValueKind == JsonValueKind.Array && pos.GetArrayLength() == 3)
            Position = (pos[0].GetDouble(), pos[1].GetDouble(), pos[2].GetDouble());
        if (s is null) return;
        s.StartSystem ??= System;
        s.EndSystem = System;
        if (Position is { } p && s.Details is { } d)
        {
            var sol = Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
            if (sol > (d.FarthestFromSol ?? -1)) d.FarthestFromSol = sol;
        }
        if (!jump) return;
        s.Jumps++;
        s.DistanceLy += Double(e, "JumpDist") ?? 0;
        s.Details?.VisitList.Add(new SessionVisit(Arrived ?? DateTimeOffset.MinValue, System ?? "?", Str(e, "StarClass") ?? _nextStar, Double(e, "JumpDist") ?? 0));
    }

    private static DockedStation StationFrom(JsonElement e)
    {
        List<string> services = [];
        if (e.TryGetProperty("StationServices", out var sv) && sv.ValueKind == JsonValueKind.Array)
            foreach (var x in sv.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String) services.Add(x.GetString()!);
        int? small = null, medium = null, large = null;
        if (e.TryGetProperty("LandingPads", out var pads) && pads.ValueKind == JsonValueKind.Object)
        {
            small = Int(pads, "Small");
            medium = Int(pads, "Medium");
            large = Int(pads, "Large");
        }
        string? faction = e.TryGetProperty("StationFaction", out var f) && f.ValueKind == JsonValueKind.Object ? Str(f, "Name") : null;
        return new DockedStation(
            Str(e, "StationName") ?? "?",
            Str(e, "StationType") ?? "",
            Str(e, "StationEconomy_Localised") ?? Str(e, "StationEconomy"),
            string.IsNullOrEmpty(faction) ? null : faction,
            Double(e, "DistFromStarLS"),
            small, medium, large,
            services);
    }

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.TryGetInt64(out var l) ? l : (long)v.GetDouble()
            : null;

    private static int? Int(JsonElement e, string key) => Long(e, key) is { } l ? (int)l : null;

    private static double? Double(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static bool? Bool(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
