using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>What kind of construction a depot is for.</summary>
public enum DepotKind
{
    /// <summary>A System Colonisation Ship: the first port of a newly claimed system.</summary>
    ColonisationShip,
    /// <summary>An orbital construction site (a station or outpost being built).</summary>
    Orbital,
    /// <summary>A planetary construction site (a surface port or settlement being built).</summary>
    Surface,
    /// <summary>The journal did not say.</summary>
    Unknown,
}

/// <summary>How you are involved with a depot, as far as the journal shows.</summary>
public enum Involvement
{
    /// <summary>In a system you claimed (and have not released).</summary>
    Claimed,
    /// <summary>You delivered to it.</summary>
    Contributed,
    /// <summary>You only docked there: most likely another commander's project.</summary>
    Visited,
}

/// <summary>One commodity a depot asks for.</summary>
/// <param name="Payment">What the depot pays per tonne delivered.</param>
public sealed record DepotResource(string Symbol, string Name, long Required, long Provided, long Payment)
{
    public long Remaining => Math.Max(0, Required - Provided);
    public bool IsDone => Remaining == 0;
    public double Progress => Required > 0 ? Math.Min(1.0, (double)Provided / Required) : 1.0;
}

/// <summary>
/// A construction depot (colonisation ship or construction site). The game writes a depot's snapshot
/// (ColonisationConstructionDepot) only while you are docked there, so every figure is from your last visit.
/// </summary>
public sealed class Depot
{
    public long MarketId { get; init; }
    public string System { get; set; } = "";
    public long SystemAddress { get; set; }
    public string Station { get; set; } = "";
    public DepotKind Kind { get; set; } = DepotKind.Unknown;

    /// <summary>The depot's system in the galaxy, when the journal said (you jumped or logged in there).</summary>
    public (double X, double Y, double Z)? Position { get; set; }

    /// <summary>0 to 1.</summary>
    public double Progress { get; set; }
    public bool Complete { get; set; }
    public bool Failed { get; set; }
    public IReadOnlyList<DepotResource> Resources { get; set; } = [];

    /// <summary>The last snapshot (your last visit with the depot screen open).</summary>
    public DateTimeOffset Updated { get; set; }
    public DateTimeOffset FirstSeen { get; set; }

    /// <summary>What you delivered, tonnes per commodity symbol.</summary>
    public Dictionary<string, long> Delivered { get; } = new(StringComparer.OrdinalIgnoreCase);

    public long RequiredTons => Resources.Sum(r => r.Required);
    public long ProvidedTons => Resources.Sum(r => r.Provided);
    public long RemainingTons => Resources.Sum(r => r.Remaining);
    public long DeliveredTons => Delivered.Values.Sum();
    public bool IsFinished => Complete || Failed;

    /// <summary>Unfinished and not updated for <see cref="ColonisationTracker.StaleAfter"/>: finished or expired by now, or moved on.</summary>
    public bool IsStale(DateTimeOffset now) => !IsFinished && now - Updated >= ColonisationTracker.StaleAfter;

    /// <summary>What the depot still pays for everything it needs.</summary>
    public long RemainingPayment => Resources.Sum(r => r.Remaining * r.Payment);
}

/// <summary>A system you claimed for colonisation.</summary>
public sealed class Claim
{
    public string System { get; init; } = "";
    public long SystemAddress { get; init; }
    public DateTimeOffset Claimed { get; init; }
    public DateTimeOffset? BeaconDeployed { get; set; }
    public DateTimeOffset? Released { get; set; }
    public bool IsReleased => Released is not null;
}

/// <summary>One delivery to a depot (one commodity of a ColonisationContribution).</summary>
public sealed record Delivery(DateTimeOffset Time, long MarketId, string Station, string System, string Symbol, string Name, long Tons);

/// <summary>
/// System colonisation from the journal: the construction depots you docked at, what they still need, what you
/// delivered, and the systems you claimed. The journal does not say whose project a depot is: it counts as yours when
/// you claimed its system or delivered to it.
/// </summary>
public sealed class ColonisationTracker
{
    /// <summary>A colonisation ship has four weeks to be finished, so a depot last seen this long ago has moved on.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(28);

    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "LoadGame", "Location", "Docked", "Undocked", "FSDJump", "CarrierJump", "Died",
        "ColonisationConstructionDepot", "ColonisationContribution",
        "ColonisationSystemClaim", "ColonisationSystemClaimRelease", "ColonisationBeaconDeployed",
    };

    private string? _system;
    private long _systemAddress;
    private (double X, double Y, double Z)? _position;
    private (long MarketId, string Station, string System, long SystemAddress, string? Type)? _docked;

    /// <summary>Every depot seen, by market id.</summary>
    public Dictionary<long, Depot> Depots { get; } = [];

    /// <summary>Your claims, oldest first.</summary>
    public List<Claim> Claims { get; } = [];

    /// <summary>Your deliveries, oldest first.</summary>
    public List<Delivery> Deliveries { get; } = [];

    /// <summary>The depot you are docked at, if you are docked at one.</summary>
    public Depot? DockedDepot => _docked is { } d ? Depots.GetValueOrDefault(d.MarketId) : null;

    public Involvement InvolvementOf(Depot d)
    {
        if (d.SystemAddress != 0 && Claims.Any(c => c.SystemAddress == d.SystemAddress && !c.IsReleased)) return Involvement.Claimed;
        if (d.System.Length > 0 && Claims.Any(c => c.SystemAddress == 0 && !c.IsReleased && c.System.Equals(d.System, StringComparison.OrdinalIgnoreCase)))
            return Involvement.Claimed;
        return d.DeliveredTons > 0 ? Involvement.Contributed : Involvement.Visited;
    }

    /// <summary>Your unfinished, up-to-date constructions (claimed or delivered to), most recently updated first.</summary>
    public IEnumerable<Depot> Active(DateTimeOffset now) => Depots.Values
        .Where(d => !d.IsFinished && !d.IsStale(now) && InvolvementOf(d) != Involvement.Visited)
        .OrderByDescending(d => d.Updated);

    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        switch (eventName)
        {
            case "LoadGame":
            case "Died":
                _docked = null;
                return false;
            case "Location":
            case "FSDJump":
            case "CarrierJump":
                _system = J.Str(e, "StarSystem") ?? _system;
                _systemAddress = J.Long(e, "SystemAddress") ?? _systemAddress;
                _position = StarPos(e) ?? (eventName == "Location" ? _position : null);
                if (eventName == "FSDJump") _docked = null;
                else if (J.Bool(e, "Docked")) Dock(e);
                else if (eventName == "Location") _docked = null;
                return false;
            case "Docked":
                _system = J.Str(e, "StarSystem") ?? _system;
                _systemAddress = J.Long(e, "SystemAddress") ?? _systemAddress;
                Dock(e);
                // A depot already known learns where it is (an older snapshot may have come without a dock).
                return _docked is { } d && Depots.TryGetValue(d.MarketId, out var known) && Place(known, timestamp);
            case "Undocked":
                _docked = null;
                return false;
            case "ColonisationConstructionDepot":
                return OnDepot(e, timestamp);
            case "ColonisationContribution":
                return OnContribution(e, timestamp);
            case "ColonisationSystemClaim":
            {
                var (name, address) = SystemOf(e);
                if (name.Length == 0 && address == 0) return false;
                Claims.Add(new Claim { System = name, SystemAddress = address, Claimed = timestamp });
                return true;
            }
            case "ColonisationSystemClaimRelease":
            {
                var (name, address) = SystemOf(e);
                var changed = false;
                foreach (var c in Claims.Where(c => !c.IsReleased && Same(c, name, address)))
                {
                    c.Released = timestamp;
                    changed = true;
                }
                return changed;
            }
            case "ColonisationBeaconDeployed":
            {
                var (name, address) = SystemOf(e);
                if (name.Length == 0 && address == 0) return false;
                var claim = Claims.LastOrDefault(c => !c.IsReleased && Same(c, name, address));
                if (claim is null)
                {
                    claim = new Claim { System = name, SystemAddress = address, Claimed = timestamp };
                    Claims.Add(claim);
                }
                claim.BeaconDeployed ??= timestamp;
                return true;
            }
        }
        return false;
    }

    /// <summary>"$EXT_PANEL_ColonisationShip; Hind's Pride" → "Hind's Pride"; a bare symbol → "Colonisation Ship".</summary>
    public static string CleanStation(string? raw)
    {
        var s = raw?.Trim() ?? "";
        if (s.StartsWith('$') && s.IndexOf(';') is var i and > 0)
        {
            var rest = s[(i + 1)..].Trim();
            return rest.Length > 0 ? rest : s.Contains("ColonisationShip", StringComparison.OrdinalIgnoreCase) ? "Colonisation Ship" : s[1..i];
        }
        return s;
    }

    public static DepotKind KindOf(string? rawStation, string? stationType)
    {
        if (rawStation?.TrimStart().StartsWith("$EXT_PANEL_ColonisationShip", StringComparison.OrdinalIgnoreCase) == true) return DepotKind.ColonisationShip;
        if (stationType is { } t)
        {
            if (t.Equals("PlanetaryConstructionDepot", StringComparison.OrdinalIgnoreCase)) return DepotKind.Surface;
            if (t.Equals("SpaceConstructionDepot", StringComparison.OrdinalIgnoreCase)) return DepotKind.Orbital;
        }
        if (rawStation is { } n)
        {
            if (n.StartsWith("Planetary Construction Site", StringComparison.OrdinalIgnoreCase)) return DepotKind.Surface;
            if (n.StartsWith("Orbital Construction Site", StringComparison.OrdinalIgnoreCase)) return DepotKind.Orbital;
        }
        return DepotKind.Unknown;
    }

    private void Dock(JsonElement e)
    {
        if (J.Long(e, "MarketID") is not { } id || id == 0)
        {
            _docked = null;
            return;
        }
        _docked = (id, J.Str(e, "StationName") ?? "", J.Str(e, "StarSystem") ?? _system ?? "", J.Long(e, "SystemAddress") ?? _systemAddress,
            J.Str(e, "StationType"));
    }

    /// <summary>Puts a depot where you are docked; true when that changed anything.</summary>
    private bool Place(Depot depot, DateTimeOffset timestamp)
    {
        if (_docked is not { } d || d.MarketId != depot.MarketId) return false;
        var station = CleanStation(d.Station);
        var kind = KindOf(d.Station, d.Type);
        var position = d.System.Equals(_system ?? "", StringComparison.OrdinalIgnoreCase) ? _position ?? depot.Position : depot.Position;
        if (depot.System == d.System && depot.SystemAddress == d.SystemAddress && depot.Station == station
            && (kind == DepotKind.Unknown || depot.Kind == kind) && depot.Position == position)
            return false;
        depot.System = d.System;
        depot.SystemAddress = d.SystemAddress;
        if (station.Length > 0) depot.Station = station;
        if (kind != DepotKind.Unknown) depot.Kind = kind;
        depot.Position = position;
        if (depot.FirstSeen == default) depot.FirstSeen = timestamp;
        return true;
    }

    private bool OnDepot(JsonElement e, DateTimeOffset timestamp)
    {
        if (J.Long(e, "MarketID") is not { } id || id == 0) return false;
        if (!Depots.TryGetValue(id, out var depot))
        {
            // A depot is placed only by the station you are docked at, since the snapshot names no system or station.
            if (_docked?.MarketId != id) return false;
            depot = new Depot { MarketId = id, FirstSeen = timestamp };
            Depots[id] = depot;
        }
        Place(depot, timestamp);
        depot.Progress = e.TryGetProperty("ConstructionProgress", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : depot.Progress;
        depot.Complete = J.Bool(e, "ConstructionComplete");
        depot.Failed = J.Bool(e, "ConstructionFailed");
        if (e.TryGetProperty("ResourcesRequired", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            var resources = new List<DepotResource>();
            foreach (var r in list.EnumerateArray())
            {
                var raw = J.Str(r, "Name") ?? "";
                var symbol = Commodity.Symbol(raw);
                if (symbol.Length == 0) continue;
                resources.Add(new DepotResource(symbol, NameOf(r, symbol), J.Long(r, "RequiredAmount") ?? 0, J.Long(r, "ProvidedAmount") ?? 0,
                    J.Long(r, "Payment") ?? 0));
            }
            depot.Resources = resources;
        }
        depot.Updated = timestamp;
        return true;
    }

    private bool OnContribution(JsonElement e, DateTimeOffset timestamp)
    {
        if (J.Long(e, "MarketID") is not { } id || id == 0) return false;
        if (!e.TryGetProperty("Contributions", out var list) || list.ValueKind != JsonValueKind.Array) return false;
        if (!Depots.TryGetValue(id, out var depot) && _docked?.MarketId == id)
        {
            // Delivered before the depot screen wrote a snapshot: keep the depot so the delivery has a home.
            depot = new Depot { MarketId = id, FirstSeen = timestamp, Updated = timestamp };
            Depots[id] = depot;
            Place(depot, timestamp);
        }
        var station = depot?.Station ?? (_docked?.MarketId == id ? CleanStation(_docked?.Station) : "");
        var system = depot?.System ?? (_docked?.MarketId == id ? _docked?.System ?? "" : "");
        var changed = false;
        foreach (var c in list.EnumerateArray())
        {
            var symbol = Commodity.Symbol(J.Str(c, "Name") ?? "");
            var tons = J.Long(c, "Amount") ?? 0;
            if (symbol.Length == 0 || tons <= 0) continue;
            Deliveries.Add(new Delivery(timestamp, id, station, system, symbol, NameOf(c, symbol), tons));
            if (depot is not null)
            {
                depot.Delivered[symbol] = depot.Delivered.GetValueOrDefault(symbol) + tons;
                // The depot counts it at once; the next snapshot gives the exact figures.
                depot.Resources = [.. depot.Resources.Select(r => r.Symbol == symbol ? r with { Provided = Math.Min(r.Required, r.Provided + tons) } : r)];
            }
            changed = true;
        }
        return changed;
    }

    private (string Name, long Address) SystemOf(JsonElement e)
    {
        var name = J.Str(e, "StarSystem");
        var address = J.Long(e, "SystemAddress");
        if (name is null && address is null) return (_system ?? "", _systemAddress);
        return (name ?? "", address ?? 0);
    }

    private static bool Same(Claim c, string name, long address) =>
        address != 0 && c.SystemAddress != 0 ? c.SystemAddress == address : c.System.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static string NameOf(JsonElement e, string symbol) =>
        J.Str(e, "Name_Localised") is { Length: > 0 } n ? n : CommodityCatalog.NameOf(symbol);

    private static (double X, double Y, double Z)? StarPos(JsonElement e) =>
        e.TryGetProperty("StarPos", out var sp) && sp.ValueKind == JsonValueKind.Array && sp.GetArrayLength() == 3
            ? (sp[0].GetDouble(), sp[1].GetDouble(), sp[2].GetDouble())
            : null;
}
