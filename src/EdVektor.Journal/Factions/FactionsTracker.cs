using System.Text.Json;

namespace EdVektor.Journal.Factions;

/// <summary>What a piece of BGS work was. The order is the order of the columns on the page.</summary>
public enum BgsKind
{
    /// <summary>Mission influence: the amount is the number of "+" (negative when the trend is down).</summary>
    MissionInfluence,
    /// <summary>Bounty vouchers handed in (credits).</summary>
    Bounty,
    /// <summary>Combat bonds handed in (credits).</summary>
    CombatBond,
    /// <summary>Trade profit at a station (credits).</summary>
    Trade,
    /// <summary>Cartographic data sold (credits).</summary>
    Exploration,
    /// <summary>Exobiology data sold (credits).</summary>
    Exobiology,
    /// <summary>Search and rescue handed in (credits).</summary>
    SearchAndRescue,
    /// <summary>Black market sales (credits).</summary>
    BlackMarket,
    /// <summary>Missions failed or abandoned (count).</summary>
    MissionFailed,
    /// <summary>Murders (count).</summary>
    Murder,
    /// <summary>Other crimes (count).</summary>
    Crime,
}

public static class BgsKinds
{
    public static readonly IReadOnlyList<BgsKind> All = Enum.GetValues<BgsKind>();

    public static string Label(this BgsKind kind) => kind switch
    {
        BgsKind.MissionInfluence => "Mission influence",
        BgsKind.Bounty => "Bounties",
        BgsKind.CombatBond => "Combat bonds",
        BgsKind.Trade => "Trade profit",
        BgsKind.Exploration => "Cartographics",
        BgsKind.Exobiology => "Exobiology",
        BgsKind.SearchAndRescue => "Search & rescue",
        BgsKind.BlackMarket => "Black market",
        BgsKind.MissionFailed => "Missions failed",
        BgsKind.Murder => "Murders",
        _ => "Other crimes",
    };

    /// <summary>Does the work help the faction (true) or hurt it (false)? Black market sales hurt the station's owner.</summary>
    public static bool Helps(this BgsKind kind) =>
        kind is not (BgsKind.MissionFailed or BgsKind.Murder or BgsKind.Crime or BgsKind.BlackMarket);

    /// <summary>Is the amount credits (true) or a count?</summary>
    public static bool IsCredits(this BgsKind kind) =>
        kind is BgsKind.Bounty or BgsKind.CombatBond or BgsKind.Trade or BgsKind.Exploration or BgsKind.Exobiology
            or BgsKind.SearchAndRescue or BgsKind.BlackMarket;
}

/// <summary>One piece of work that moves a faction's influence, with the system it counts in.</summary>
public sealed record BgsAction(DateTimeOffset Time, long SystemAddress, string System, string Faction, BgsKind Kind, long Amount);

/// <summary>Merits earned for your power (one PowerplayMerits event), and where you were.</summary>
public sealed record MeritGain(DateTimeOffset Time, long Gained, long Total, string Power, string? System);

/// <summary>A faction in a system as the game listed it on arrival.</summary>
/// <param name="Influence">0 to 1.</param>
/// <param name="MyReputation">-100 to 100; null when the game did not say.</param>
public sealed record SystemFaction(
    string Name,
    string State,
    string Government,
    string Allegiance,
    double Influence,
    string Happiness,
    double? MyReputation,
    IReadOnlyList<string> ActiveStates,
    IReadOnlyList<(string State, int Trend)> PendingStates,
    IReadOnlyList<(string State, int Trend)> RecoveringStates);

/// <summary>One side of a war or election.</summary>
public sealed record ConflictSide(string Name, string Stake, int WonDays);

/// <summary>A war, civil war or election going on in the system.</summary>
public sealed record FactionConflict(string WarType, string Status, ConflictSide Faction1, ConflictSide Faction2);

/// <summary>A power's progress in a contested system.</summary>
public sealed record PowerConflict(string Power, double Progress);

/// <summary>Who runs a system and how, as the game told it the last time you arrived.</summary>
public sealed record SystemPolitics(
    string System,
    long SystemAddress,
    DateTimeOffset Time,
    string Allegiance,
    string Government,
    string Economy,
    string SecondEconomy,
    string Security,
    long Population,
    string? ControllingFaction,
    string? ControllingFactionState,
    IReadOnlyList<SystemFaction> Factions,
    IReadOnlyList<FactionConflict> Conflicts,
    string? ControllingPower,
    IReadOnlyList<string> Powers,
    string? PowerplayState,
    double? ControlProgress,
    long? Reinforcement,
    long? Undermining,
    IReadOnlyList<PowerConflict> PowerConflicts);

/// <summary>Your pledge: the power, rank and merits.</summary>
public sealed record PowerPledge(string Power, int Rank, long Merits, long TimePledgedSeconds, DateTimeOffset Since);

/// <summary>A faction you have met, with your reputation the last time the game told it.</summary>
public sealed record KnownFaction(string Name, string Allegiance, string Government, double? Reputation,
    DateTimeOffset LastSeen, string LastSystem, int Systems);

/// <summary>Your standing with the superpowers (-100 to 100).</summary>
public sealed record SuperpowerStanding(double? Empire, double? Federation, double? Alliance, double? Independent, DateTimeOffset Time);

/// <summary>
/// Follows factions and Powerplay in the journal: the BGS work you do (missions, vouchers, trade, data, crimes) and
/// which faction it counts for, the factions and politics of every system you arrive in, your reputation with them
/// and the superpowers, and your Powerplay pledge and merits.
/// </summary>
public sealed class FactionsTracker
{
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "Location", "FSDJump", "CarrierJump", "Docked", "Undocked",
        "MissionAccepted", "MissionCompleted", "MissionFailed", "MissionAbandoned",
        "RedeemVoucher", "MarketSell", "MultiSellExplorationData", "SellExplorationData", "SellOrganicData",
        "SearchAndRescue", "CommitCrime", "Reputation",
        "Powerplay", "PowerplayJoin", "PowerplayLeave", "PowerplayDefect", "PowerplayRank", "PowerplayMerits",
    };

    /// <summary>How many earlier arrivals are kept per system for the influence change.</summary>
    private const int SnapshotsKept = 12;

    private readonly List<BgsAction> _actions = [];
    private readonly List<MeritGain> _merits = [];
    private readonly Dictionary<long, string> _systemNames = [];
    private readonly Dictionary<long, string> _missionFactions = [];
    private readonly Dictionary<long, List<(DateTimeOffset Time, Dictionary<string, double> Influence)>> _snapshots = [];
    private readonly Dictionary<string, KnownFaction> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<long>> _knownSystems = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, SystemPolitics> _systems = [];

    private string _system = "";
    private long _address;
    private string? _stationFaction;

    public IReadOnlyList<BgsAction> Actions => _actions;
    public IReadOnlyList<MeritGain> Merits => _merits;

    /// <summary>The system you are in, as the last arrival told it (null before any).</summary>
    public SystemPolitics? Current { get; private set; }

    /// <summary>The last politics seen in a system (by SystemAddress).</summary>
    public SystemPolitics? PoliticsOf(long systemAddress) => _systems.GetValueOrDefault(systemAddress);

    public PowerPledge? Pledge { get; private set; }
    public SuperpowerStanding? Superpowers { get; private set; }
    public IReadOnlyCollection<KnownFaction> KnownFactions => _known.Values;

    /// <summary>The name of a system seen in the journal, or null.</summary>
    public string? SystemName(long address) => _systemNames.GetValueOrDefault(address);

    /// <summary>
    /// A faction's influence change in a system since <paramref name="since"/>: the latest influence and the one at
    /// the last arrival before then (or the first arrival after it). Null when there is nothing to compare.
    /// </summary>
    public (double Latest, double? Change)? InfluenceOf(long systemAddress, string faction, DateTimeOffset since)
    {
        if (!_snapshots.TryGetValue(systemAddress, out var list) || list.Count == 0) return null;
        if (!list[^1].Influence.TryGetValue(faction, out var latest)) return null;
        var before = list.LastOrDefault(s => s.Time <= since);
        var baseline = before.Influence ?? list.FirstOrDefault(s => s.Time > since).Influence;
        if (baseline is null || ReferenceEquals(baseline, list[^1].Influence) || !baseline.TryGetValue(faction, out var then))
            return (latest, null);
        return (latest, latest - then);
    }

    /// <summary>Takes one journal event; true when it changed something.</summary>
    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        switch (eventName)
        {
            case "Location" or "FSDJump" or "CarrierJump":
                Arrive(eventName, timestamp, e);
                return true;
            case "Docked":
                _stationFaction = Faction(e, "StationFaction");
                return false;
            case "Undocked":
                _stationFaction = null;
                return false;
            case "MissionAccepted":
                if (Long(e, "MissionID") is { } id && Str(e, "Faction") is { Length: > 0 } f) _missionFactions[id] = f;
                return false;
            case "MissionCompleted":
                return MissionCompleted(timestamp, e);
            case "MissionFailed" or "MissionAbandoned":
                if (Long(e, "MissionID") is { } mid && _missionFactions.Remove(mid, out var mf))
                    return Push(timestamp, _address, _system, mf, BgsKind.MissionFailed, 1);
                return false;
            case "RedeemVoucher":
                return Voucher(timestamp, e);
            case "MarketSell":
            {
                if (_stationFaction is null) return false;
                var profit = (Long(e, "TotalSale") ?? 0) - (Long(e, "AvgPricePaid") ?? 0) * (Long(e, "Count") ?? 0);
                var kind = Bool(e, "BlackMarket") ? BgsKind.BlackMarket : BgsKind.Trade;
                return profit > 0 && Push(timestamp, _address, _system, _stationFaction, kind, profit);
            }
            case "MultiSellExplorationData" or "SellExplorationData":
                return _stationFaction is not null
                    && Push(timestamp, _address, _system, _stationFaction, BgsKind.Exploration, Long(e, "TotalEarnings") ?? 0);
            case "SellOrganicData":
            {
                if (_stationFaction is null) return false;
                long total = 0;
                foreach (var b in Items(e, "BioData")) total += (Long(b, "Value") ?? 0) + (Long(b, "Bonus") ?? 0);
                return Push(timestamp, _address, _system, _stationFaction, BgsKind.Exobiology, total);
            }
            case "SearchAndRescue":
                return _stationFaction is not null
                    && Push(timestamp, _address, _system, _stationFaction, BgsKind.SearchAndRescue, Long(e, "Reward") ?? 0);
            case "CommitCrime":
            {
                var crime = Str(e, "CrimeType") ?? "";
                var kind = crime.Contains("murder", StringComparison.OrdinalIgnoreCase) ? BgsKind.Murder : BgsKind.Crime;
                return Push(timestamp, _address, _system, Str(e, "Faction") ?? "", kind, 1);
            }
            case "Reputation":
                Superpowers = new SuperpowerStanding(Dbl(e, "Empire"), Dbl(e, "Federation"), Dbl(e, "Alliance"),
                    Dbl(e, "Independent"), timestamp);
                return true;
            case "Powerplay":
                Pledge = new PowerPledge(Str(e, "Power") ?? "", (int)(Long(e, "Rank") ?? 0), Long(e, "Merits") ?? 0,
                    Long(e, "TimePledged") ?? 0, Pledge?.Power == Str(e, "Power") ? Pledge!.Since : timestamp);
                return true;
            case "PowerplayJoin":
                Pledge = new PowerPledge(Str(e, "Power") ?? "", 1, 0, 0, timestamp);
                return true;
            case "PowerplayDefect":
                Pledge = new PowerPledge(Str(e, "ToPower") ?? "", 1, 0, 0, timestamp);
                return true;
            case "PowerplayLeave":
                Pledge = null;
                return true;
            case "PowerplayRank":
                if (Pledge is null || Long(e, "Rank") is not { } rank) return false;
                Pledge = Pledge with { Rank = (int)rank };
                return true;
            case "PowerplayMerits":
            {
                var power = Str(e, "Power") ?? Pledge?.Power ?? "";
                var gained = Long(e, "MeritsGained") ?? 0;
                var total = Long(e, "TotalMerits") ?? (Pledge?.Merits ?? 0) + gained;
                _merits.Add(new MeritGain(timestamp, gained, total, power, _system.Length > 0 ? _system : null));
                Pledge = Pledge is null || Pledge.Power != power
                    ? new PowerPledge(power, Pledge?.Rank ?? 1, total, Pledge?.TimePledgedSeconds ?? 0, Pledge?.Since ?? timestamp)
                    : Pledge with { Merits = total };
                return true;
            }
        }
        return false;
    }

    // ---- Events -------------------------------------------------------------------------------

    private void Arrive(string eventName, DateTimeOffset time, JsonElement e)
    {
        _system = Str(e, "StarSystem") ?? _system;
        _address = Long(e, "SystemAddress") ?? _address;
        if (_system.Length > 0 && _address != 0) _systemNames[_address] = _system;
        // A Location while docked says the station's faction; a jump leaves the station behind.
        _stationFaction = eventName == "Location" && Bool(e, "Docked") ? Faction(e, "StationFaction") : null;

        var factions = Items(e, "Factions").Select(ReadFaction).Where(f => f.Name.Length > 0 && !IsCarrier(f.Name)).ToList();
        var politics = new SystemPolitics(
            _system, _address, time,
            Str(e, "SystemAllegiance") ?? "",
            Localised(e, "SystemGovernment"),
            Localised(e, "SystemEconomy"),
            Localised(e, "SystemSecondEconomy"),
            Localised(e, "SystemSecurity"),
            Long(e, "Population") ?? 0,
            Faction(e, "SystemFaction"),
            e.TryGetProperty("SystemFaction", out var sf) && sf.ValueKind == JsonValueKind.Object ? Str(sf, "FactionState") : null,
            factions,
            [.. Items(e, "Conflicts").Select(ReadConflict)],
            Str(e, "ControllingPower"),
            [.. Items(e, "Powers").Where(p => p.ValueKind == JsonValueKind.String).Select(p => p.GetString()!)],
            Str(e, "PowerplayState"),
            Dbl(e, "PowerplayStateControlProgress"),
            Long(e, "PowerplayStateReinforcement"),
            Long(e, "PowerplayStateUndermining"),
            [.. Items(e, "PowerplayConflictProgress").Select(p => new PowerConflict(Str(p, "Power") ?? "", Dbl(p, "ConflictProgress") ?? 0))]);
        Current = politics;
        if (_address == 0) return;
        _systems[_address] = politics;
        if (factions.Count == 0) return;

        if (!_snapshots.TryGetValue(_address, out var list)) _snapshots[_address] = list = [];
        var influence = factions.ToDictionary(f => f.Name, f => f.Influence, StringComparer.OrdinalIgnoreCase);
        if (list.Count == 0 || !SameInfluence(list[^1].Influence, influence))
        {
            list.Add((time, influence));
            if (list.Count > SnapshotsKept) list.RemoveAt(0);
        }

        foreach (var f in factions)
        {
            if (!_knownSystems.TryGetValue(f.Name, out var systems)) _knownSystems[f.Name] = systems = [];
            systems.Add(_address);
            var reputation = f.MyReputation ?? _known.GetValueOrDefault(f.Name)?.Reputation;
            _known[f.Name] = new KnownFaction(f.Name, f.Allegiance, f.Government, reputation, time, _system, systems.Count);
        }
    }

    private bool MissionCompleted(DateTimeOffset time, JsonElement e)
    {
        if (Long(e, "MissionID") is { } id) _missionFactions.Remove(id);
        var changed = false;
        foreach (var fe in Items(e, "FactionEffects"))
        {
            var faction = Str(fe, "Faction") ?? "";
            foreach (var inf in Items(fe, "Influence"))
            {
                var plus = (Str(inf, "Influence") ?? "").Count(c => c == '+');
                var sign = (Str(inf, "Trend") ?? "").StartsWith("Down", StringComparison.OrdinalIgnoreCase) ? -1 : 1;
                var address = Long(inf, "SystemAddress") ?? _address;
                var system = address == _address && _system.Length > 0 ? _system
                    : _systemNames.GetValueOrDefault(address) ?? "Unknown system";
                changed |= Push(time, address, system, faction, BgsKind.MissionInfluence, plus * sign);
            }
        }
        return changed;
    }

    private bool Voucher(DateTimeOffset time, JsonElement e)
    {
        var type = (Str(e, "Type") ?? "").ToLowerInvariant();
        if (type == "bounty")
        {
            var changed = false;
            var any = false;
            foreach (var f in Items(e, "Factions"))
            {
                any = true;
                changed |= Push(time, _address, _system, Str(f, "Faction") ?? "", BgsKind.Bounty, Long(f, "Amount") ?? 0);
            }
            if (!any && Str(e, "Faction") is { } one) changed |= Push(time, _address, _system, one, BgsKind.Bounty, Long(e, "Amount") ?? 0);
            return changed;
        }
        if (type == "combatbond" && Str(e, "Faction") is { } bondFaction)
            return Push(time, _address, _system, bondFaction, BgsKind.CombatBond, Long(e, "Amount") ?? 0);
        return false;
    }

    private bool Push(DateTimeOffset time, long address, string system, string faction, BgsKind kind, long amount)
    {
        // Fleet carriers report the pseudo-faction "FleetCarrier": they are outside the BGS. So is work nobody owns.
        if (faction.Length == 0 || amount == 0 || IsCarrier(faction)) return false;
        _actions.Add(new BgsAction(time, address, system.Length > 0 ? system : "Unknown system", faction, kind, amount));
        return true;
    }

    private static bool IsCarrier(string faction) => faction.Equals("FleetCarrier", StringComparison.OrdinalIgnoreCase);

    // ---- Reading ------------------------------------------------------------------------------

    private static SystemFaction ReadFaction(JsonElement f) => new(
        Str(f, "Name") ?? "",
        Str(f, "FactionState") ?? "None",
        Str(f, "Government") ?? "",
        Str(f, "Allegiance") ?? "",
        Dbl(f, "Influence") ?? 0,
        Localised(f, "Happiness"),
        Dbl(f, "MyReputation"),
        [.. Items(f, "ActiveStates").Select(s => Str(s, "State") ?? "").Where(s => s.Length > 0)],
        [.. Items(f, "PendingStates").Select(s => (Str(s, "State") ?? "", (int)(Long(s, "Trend") ?? 0))).Where(s => s.Item1.Length > 0)],
        [.. Items(f, "RecoveringStates").Select(s => (Str(s, "State") ?? "", (int)(Long(s, "Trend") ?? 0))).Where(s => s.Item1.Length > 0)]);

    private static FactionConflict ReadConflict(JsonElement c)
    {
        static ConflictSide Side(JsonElement c, string name) =>
            c.TryGetProperty(name, out var s) && s.ValueKind == JsonValueKind.Object
                ? new ConflictSide(Str(s, "Name") ?? "", Str(s, "Stake") ?? "", (int)(Long(s, "WonDays") ?? 0))
                : new ConflictSide("", "", 0);
        return new FactionConflict(Str(c, "WarType") ?? "", Str(c, "Status") ?? "", Side(c, "Faction1"), Side(c, "Faction2"));
    }

    private static bool SameInfluence(Dictionary<string, double> a, Dictionary<string, double> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && Math.Abs(v - kv.Value) < 1e-6);

    private static string? Faction(JsonElement e, string name) =>
        e.TryGetProperty(name, out var f) && f.ValueKind == JsonValueKind.Object && Str(f, "Name") is { Length: > 0 } n ? n : null;

    /// <summary>The _Localised text when there is one, else the plain value without "$…;" wrapping.</summary>
    private static string Localised(JsonElement e, string name)
    {
        if (Str(e, name + "_Localised") is { Length: > 0 } loc) return loc;
        var raw = Str(e, name) ?? "";
        return raw.StartsWith('$') ? "" : raw;
    }

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.TryGetInt64(out var l) ? l : (long)Math.Round(v.GetDouble())
            : null;

    private static double? Dbl(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>BGS and Powerplay time: the daily tick and the weekly Powerplay cycle.</summary>
public static class BgsTime
{
    /// <summary>The last daily tick at <paramref name="tickHourUtc"/> (0–23) at or before <paramref name="now"/>.</summary>
    public static DateTimeOffset LastTick(DateTimeOffset now, int tickHourUtc)
    {
        var utc = now.ToUniversalTime();
        var tick = new DateTimeOffset(utc.Year, utc.Month, utc.Day, Math.Clamp(tickHourUtc, 0, 23), 0, 0, TimeSpan.Zero);
        return tick <= utc ? tick : tick.AddDays(-1);
    }

    /// <summary>Start of the current Powerplay cycle: the last Thursday 07:00 UTC.</summary>
    public static DateTimeOffset CycleStart(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        var day = new DateTimeOffset(utc.Year, utc.Month, utc.Day, 7, 0, 0, TimeSpan.Zero);
        var back = ((int)utc.DayOfWeek - (int)DayOfWeek.Thursday + 7) % 7;
        var start = day.AddDays(-back);
        return start <= utc ? start : start.AddDays(-7);
    }

    /// <summary>"Hostile", "Unfriendly", "Neutral", "Cordial", "Friendly" or "Allied" for a -100..100 reputation.</summary>
    public static string Standing(double reputation) => reputation switch
    {
        <= -90 => "Hostile",
        <= -35 => "Unfriendly",
        < 4 => "Neutral",
        < 35 => "Cordial",
        < 90 => "Friendly",
        _ => "Allied",
    };
}
