using System.Globalization;
using System.Text;
using System.Text.Json;

namespace EdVektor.Journal.Crime;

/// <summary>Where a crime stands: still owed, paid off, or gone without a payment the journal tells of.</summary>
public enum CrimeStatus
{
    Outstanding,
    Paid,
    Cleared,
}

/// <summary>Who a crime is held by: a minor faction, or (since Law and Disorder) a power too.</summary>
public enum JurisdictionKind
{
    Faction,
    Power,
}

/// <summary>
/// One crime as one jurisdiction holds it: where, against whom, and the fine or bounty that jurisdiction gave.
/// Since Law and Disorder (4.5) one <c>CommitCrime</c> lists every jurisdiction (the faction and the power), each with
/// its own amount and whether it is confirmed; an older <c>CommitCrime</c> gives one, the faction.
/// <see cref="CrimeId"/> is the same for every jurisdiction of one crime.
/// </summary>
public sealed class CrimeEntry
{
    public int CrimeId { get; init; }
    public DateTimeOffset Time { get; init; }
    public string System { get; init; } = "";
    public long Address { get; init; }
    public string Name { get; init; } = "";
    public JurisdictionKind Kind { get; init; }
    public string CrimeType { get; init; } = "";
    public string CrimeText { get; init; } = "";
    public string? Victim { get; init; }
    public long Fine { get; init; }
    public long Bounty { get; init; }
    /// <summary>Whether it is confirmed (a scan, a witness, your death …); null before 4.5, when every crime was.</summary>
    public bool? Confirmed { get; init; }
    /// <summary>Whether the jurisdiction turned hostile to you for it (4.5); null before.</summary>
    public bool? Hostile { get; init; }
    public CrimeStatus Status { get; internal set; }
    public DateTimeOffset? SettledAt { get; internal set; }
    /// <summary>How it was settled: "Paid fines", "Paid bounties", "Not wanted on arrival" …</summary>
    public string? SettledHow { get; internal set; }

    public bool IsOutstanding => Status == CrimeStatus.Outstanding;
    public bool IsUnconfirmed => Confirmed == false;
}

/// <summary>A payment of fines or bounties (PayFines, PayBounties, PayLegacyFines).</summary>
/// <param name="Kind">"Fines", "Bounties" or "Legacy fines".</param>
/// <param name="Faction">The faction (or power) paid, null when everything was paid at once.</param>
public sealed record CrimePayment(DateTimeOffset Time, string Kind, string? Faction, long Amount, string System);

/// <summary>Something that happened to you as a criminal: destroyed, or taken to a prison ship.</summary>
/// <param name="Kind">"Destroyed" or "Prison".</param>
/// <param name="Text">"Destroyed by Charles Kelly (Viper, Dangerous)", "Taken to The Pillar of Fortitude".</param>
public sealed record CrimeIncident(DateTimeOffset Time, string Kind, string Text, string System);

/// <summary>One number from the game's Statistics event, under its own key (e.g. "Total_Fines").</summary>
public sealed record CrimeStat(string Key, long Value);

/// <summary>
/// Commander › Crime: every crime you committed with the fine or bounty it gave, per system and faction, what you
/// paid off, whether the game said you were wanted when you arrived in a system, and the Crime and Smuggling
/// statistics the game writes when it starts. Since Law and Disorder (4.5) a crime is held by the faction and the
/// power each, and starts unconfirmed; being destroyed by the law takes you to a prison ship.
/// </summary>
public sealed class CrimeTracker
{
    /// <summary>The events this tracker reads.</summary>
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "Location", "FSDJump", "CarrierJump", "Docked", "Undocked", "CommitCrime", "PayFines", "PayBounties",
        "PayLegacyFines", "Died", "Statistics",
    };

    private readonly List<CrimeEntry> _crimes = [];
    private readonly List<CrimePayment> _payments = [];
    private readonly List<CrimeIncident> _incidents = [];
    private string _system = "";
    private long _address;
    private int _nextCrimeId;
    private List<string> _factionsHere = [];
    private string? _powerHere;
    private bool _died;

    /// <summary>Every crime per jurisdiction, oldest first.</summary>
    public IReadOnlyList<CrimeEntry> Crimes => _crimes;

    /// <summary>Every payment of fines or bounties, oldest first.</summary>
    public IReadOnlyList<CrimePayment> Payments => _payments;

    /// <summary>Times you were destroyed or taken to a prison ship, oldest first.</summary>
    public IReadOnlyList<CrimeIncident> Incidents => _incidents;

    /// <summary>The system you are in (from the last arrival).</summary>
    public string System => _system;

    /// <summary>Whether the game said you are wanted in the system you are in; null before the first arrival.</summary>
    public bool? WantedHere { get; private set; }

    /// <summary>The prison ship you are docked at, null when you are not at one.</summary>
    public string? Prison { get; private set; }

    /// <summary>The Crime numbers of the last Statistics event, in the game's order.</summary>
    public IReadOnlyList<CrimeStat> CrimeStats { get; private set; } = [];

    /// <summary>The Smuggling numbers of the last Statistics event, in the game's order.</summary>
    public IReadOnlyList<CrimeStat> SmugglingStats { get; private set; } = [];

    /// <summary>When the last Statistics event was written.</summary>
    public DateTimeOffset? StatsTime { get; private set; }

    /// <summary>Takes one journal event; true when it changed something.</summary>
    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        switch (eventName)
        {
            case "Location" or "FSDJump" or "CarrierJump":
                Arrive(eventName, timestamp, e);
                return true;
            case "Docked":
                Dock(timestamp, e);
                return true;
            case "Undocked":
                if (Prison is null) return false;
                Prison = null;
                return true;
            case "CommitCrime":
                Commit(timestamp, e);
                return true;
            case "PayFines":
                Pay(timestamp, e, "Fines", c => c.Fine > 0);
                return true;
            case "PayBounties":
                Pay(timestamp, e, "Bounties", c => c.Bounty > 0);
                return true;
            case "PayLegacyFines":
                // Legacy fines and bounties are the old ones; paying them clears everything still owed.
                _payments.Add(new CrimePayment(timestamp, "Legacy fines", null, Long(e, "Amount") ?? 0, _system));
                foreach (var c in _crimes.Where(c => c.IsOutstanding)) Settle(c, CrimeStatus.Paid, timestamp, "Paid legacy fines");
                return true;
            case "Died":
                _died = true;
                _incidents.Add(new CrimeIncident(timestamp, "Destroyed", Killed(e), _system));
                return true;
            case "Statistics":
                CrimeStats = Stats(e, "Crime");
                SmugglingStats = Stats(e, "Smuggling");
                StatsTime = timestamp;
                return true;
        }
        return false;
    }

    /// <summary>The fines still owed.</summary>
    public long OutstandingFines => _crimes.Where(c => c.IsOutstanding).Sum(c => c.Fine);

    /// <summary>The bounties still on you.</summary>
    public long OutstandingBounties => _crimes.Where(c => c.IsOutstanding).Sum(c => c.Bounty);

    /// <summary>The part of <see cref="OutstandingBounties"/> and <see cref="OutstandingFines"/> not confirmed yet.</summary>
    public long OutstandingUnconfirmed => _crimes.Where(c => c.IsOutstanding && c.IsUnconfirmed).Sum(c => c.Bounty + c.Fine);

    /// <summary>What is still owed, per system and jurisdiction: biggest bounty first.</summary>
    public IReadOnlyList<CrimeStanding> Outstanding() =>
    [
        .. _crimes.Where(c => c.IsOutstanding)
            .GroupBy(c => (c.Address, c.System, c.Name, c.Kind))
            .Select(g => new CrimeStanding(
                g.Key.System, g.Key.Address, g.Key.Name, g.Key.Kind,
                g.Count(), g.Sum(c => c.Fine), g.Sum(c => c.Bounty), g.Where(c => c.IsUnconfirmed).Sum(c => c.Bounty + c.Fine),
                g.Max(c => c.Time), string.Join(", ", g.Select(c => c.CrimeText).Distinct())))
            .OrderByDescending(s => s.Bounty).ThenByDescending(s => s.Fine).ThenByDescending(s => s.Last),
    ];

    /// <summary>
    /// The game's legal state for the system you are in (Status.json's LegalState). "Clean" means no bounty on you
    /// here, so confirmed bounties from crimes in this system are gone (paid, served or cleared some way the journal
    /// did not write). Crimes from the last minute are left alone: Status.json can lag behind the journal, and an
    /// unconfirmed crime does not make you wanted yet. True when something changed.
    /// </summary>
    public bool ConfirmLegalState(string? legalState, DateTimeOffset now)
    {
        if (!string.Equals(legalState, "Clean", StringComparison.OrdinalIgnoreCase) || _address == 0) return false;
        var changed = false;
        foreach (var c in _crimes.Where(c => c.IsOutstanding && c.Bounty > 0 && !c.IsUnconfirmed && c.Address == _address
                                             && c.Time < now.AddMinutes(-1)))
        {
            Settle(c, CrimeStatus.Cleared, now, "Clean here (game)");
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Who in the system you are in holds a confirmed bounty on you: a faction present here, or the power that
    /// controls it (since Law and Disorder a power holds crimes in every system it controls). Biggest first.
    /// </summary>
    public IReadOnlyList<JurisdictionStanding> WantedHereBy() =>
    [
        .. OutstandingByJurisdiction(confirmedOnly: true).Where(j => j.Bounty > 0 && (j.Kind == JurisdictionKind.Power
            ? string.Equals(j.Name, _powerHere, StringComparison.OrdinalIgnoreCase)
            : _factionsHere.Contains(j.Name, StringComparer.OrdinalIgnoreCase))),
    ];

    /// <summary>What is still owed to each faction and power, over every system: biggest bounty first.</summary>
    public IReadOnlyList<JurisdictionStanding> OutstandingByJurisdiction(bool confirmedOnly = false) =>
    [
        .. _crimes.Where(c => c.IsOutstanding && !(confirmedOnly && c.IsUnconfirmed))
            .GroupBy(c => (c.Name, c.Kind))
            .Select(g => new JurisdictionStanding(
                g.Key.Name, g.Key.Kind, g.Select(c => c.CrimeId).Distinct().Count(),
                g.Sum(c => c.Fine), g.Sum(c => c.Bounty), g.Where(c => c.IsUnconfirmed).Sum(c => c.Bounty + c.Fine),
                g.Any(c => c.Hostile == true), g.Max(c => c.Time),
                [.. g.Select(c => c.System).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)]))
            .OrderByDescending(s => s.Bounty).ThenByDescending(s => s.Fine).ThenByDescending(s => s.Last),
    ];

    // ---- Events -------------------------------------------------------------------------------

    private void Arrive(string eventName, DateTimeOffset time, JsonElement e)
    {
        _system = Str(e, "StarSystem") ?? _system;
        _address = Long(e, "SystemAddress") ?? _address;
        _powerHere = Str(e, "ControllingPower");
        _factionsHere = e.TryGetProperty("Factions", out var fs) && fs.ValueKind == JsonValueKind.Array
            ? [.. fs.EnumerateArray().Select(f => f.ValueKind == JsonValueKind.Object ? Str(f, "Name") : null).OfType<string>()]
            : [];
        Prison = null;
        if (eventName == "Location" && Bool(e, "Docked")) Dock(time, e);
        _died = false;
        // The game writes Wanted only when it is true, and 4.5 journals have not written it at all, so a missing
        // flag says nothing: only an explicit false clears. Otherwise Status.json LegalState decides (ConfirmLegalState).
        var wanted = e.TryGetProperty("Wanted", out var w) && w.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? w.ValueKind == JsonValueKind.True
            : (bool?)null;
        WantedHere = wanted;
        if (wanted != false || _address == 0) return;
        // The game says you are not wanted here: bounties from earlier crimes in this system are gone (claimed when
        // you died, cleared, or expired) even though the journal did not say how.
        foreach (var c in _crimes.Where(c => c.IsOutstanding && c.Bounty > 0 && c.Address == _address && c.Time < time))
            Settle(c, CrimeStatus.Cleared, time, "Not wanted on arrival");
    }

    private void Dock(DateTimeOffset time, JsonElement e)
    {
        if (!string.Equals(Str(e, "StationGovernment"), "$government_Prison;", StringComparison.OrdinalIgnoreCase))
        {
            Prison = null;
            return;
        }
        Prison = Str(e, "StationName") ?? "Prison ship";
        // After being destroyed the game wakes you at a prison ship: that is being taken there, not a visit.
        if (_died)
        {
            _incidents.Add(new CrimeIncident(time, "Prison", "Taken to " + Prison, Str(e, "StarSystem") ?? _system));
            // The prison stay settles the record: in 4.5 journals the bounties were gone afterwards (the
            // game's statistics counted them as received and the unconfirmed ones as cleared), with no Pay event.
            foreach (var c in _crimes.Where(c => c.IsOutstanding && c.Time < time)) Settle(c, CrimeStatus.Cleared, time, "Served in prison");
        }
        _died = false;
    }

    private void Commit(DateTimeOffset time, JsonElement e)
    {
        var type = Str(e, "CrimeType") ?? "";
        var id = _nextCrimeId++;
        var system = Str(e, "StarSystem") ?? _system;
        var address = Long(e, "SystemAddress") ?? _address;
        var text = Str(e, "CrimeType_Localised") ?? CrimeName(type);
        var victim = Str(e, "Victim_Localised") ?? Str(e, "Victim");
        CrimeEntry Entry(string name, JurisdictionKind kind, JsonElement j) => new()
        {
            CrimeId = id,
            Time = time,
            System = system,
            Address = address,
            Name = name,
            Kind = kind,
            CrimeType = type,
            CrimeText = text,
            Victim = victim,
            Fine = Long(j, "Fine") ?? 0,
            Bounty = Long(j, "Bounty") ?? 0,
            Confirmed = j.TryGetProperty("Confirmed", out var c) && c.ValueKind is JsonValueKind.True or JsonValueKind.False ? c.GetBoolean() : null,
            Hostile = j.TryGetProperty("Hostile", out var h) && h.ValueKind is JsonValueKind.True or JsonValueKind.False ? h.GetBoolean() : null,
        };

        if (e.TryGetProperty("Jurisdictions", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            // Law and Disorder (4.5): every jurisdiction that holds the crime, each with its own amount.
            foreach (var j in list.EnumerateArray())
            {
                if (j.ValueKind != JsonValueKind.Object) continue;
                var kind = string.Equals(Str(j, "Type"), "Power", StringComparison.OrdinalIgnoreCase) ? JurisdictionKind.Power : JurisdictionKind.Faction;
                _crimes.Add(Entry(Str(j, "Name_Localised") ?? Str(j, "Name") ?? "", kind, j));
            }
            return;
        }
        _crimes.Add(Entry(Str(e, "Faction_Localised") ?? Str(e, "Faction") ?? "", JurisdictionKind.Faction, e));
    }

    /// <summary>"Destroyed by Charles Kelly (Viper, Dangerous)".</summary>
    private static string Killed(JsonElement e)
    {
        if (e.TryGetProperty("Killers", out var killers) && killers.ValueKind == JsonValueKind.Array)
        {
            var names = killers.EnumerateArray().Select(k => Str(k, "Name_Localised") ?? Str(k, "Name")).Where(n => !string.IsNullOrEmpty(n)).ToList();
            return names.Count == 0 ? "Destroyed" : "Destroyed by " + string.Join(", ", names);
        }
        var name = Str(e, "KillerName_Localised") ?? Str(e, "KillerName");
        if (string.IsNullOrEmpty(name)) return "Destroyed";
        var detail = string.Join(", ", new[] { Str(e, "KillerShip_Localised") ?? ShipName(Str(e, "KillerShip")), Str(e, "KillerRank") }
            .Where(s => !string.IsNullOrEmpty(s)));
        return detail.Length == 0 ? "Destroyed by " + name : $"Destroyed by {name} ({detail})";
    }

    private static string? ShipName(string? symbol) =>
        string.IsNullOrEmpty(symbol) ? null : char.ToUpper(symbol[0], CultureInfo.InvariantCulture) + symbol[1..].Replace('_', ' ');

    private void Pay(DateTimeOffset time, JsonElement e, string kind, Func<CrimeEntry, bool> applies)
    {
        var all = Bool(e, "AllFines");
        var faction = all ? null : Str(e, "Faction_Localised") ?? Str(e, "Faction");
        if (faction is { Length: 0 }) faction = null;
        _payments.Add(new CrimePayment(time, kind, faction, Long(e, "Amount") ?? 0, _system));
        foreach (var c in _crimes.Where(c => c.IsOutstanding && applies(c)
                     && (faction is null || string.Equals(c.Name, faction, StringComparison.OrdinalIgnoreCase))))
            Settle(c, CrimeStatus.Paid, time, "Paid " + kind.ToLowerInvariant());
    }

    private static void Settle(CrimeEntry c, CrimeStatus status, DateTimeOffset time, string how)
    {
        c.Status = status;
        c.SettledAt = time;
        c.SettledHow = how;
    }

    private static List<CrimeStat> Stats(JsonElement e, string group)
    {
        if (!e.TryGetProperty(group, out var g) || g.ValueKind != JsonValueKind.Object) return [];
        var list = new List<CrimeStat>();
        foreach (var p in g.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out var v)) list.Add(new CrimeStat(p.Name, v));
            else if (p.Value.ValueKind == JsonValueKind.Number) list.Add(new CrimeStat(p.Name, (long)Math.Round(p.Value.GetDouble())));
        return list;
    }

    // ---- Names --------------------------------------------------------------------------------

    private static readonly Dictionary<string, string> CrimeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fireInNoFireZone"] = "Fire in no fire zone",
        ["fireInStation"] = "Fire in station",
        ["illegalCargo"] = "Illegal cargo",
        ["disobeyPolice"] = "Disobeying police",
        ["dumpingDangerous"] = "Dumping dangerous cargo",
        ["dumpingNearStation"] = "Dumping near station",
        ["passengerWanted"] = "Wanted passenger",
        ["recklessWeaponsDischarge"] = "Reckless weapons discharge",
        ["collidedAtSpeedInNoFireZone"] = "Collision in no fire zone",
        ["collidedAtSpeedInNoFireZone_hulldamage"] = "Collision in no fire zone",
    };

    /// <summary>"dockingMajorTresspass" → "Docking major trespass".</summary>
    public static string CrimeName(string type)
    {
        if (type.Length == 0) return "Crime";
        if (CrimeNames.TryGetValue(type, out var known)) return known;
        var words = new List<string>();
        var current = new StringBuilder();
        foreach (var ch in type.Replace('_', ' '))
        {
            if ((char.IsUpper(ch) || ch == ' ') && current.Length > 0)
            {
                words.Add(current.ToString());
                current.Clear();
            }
            if (ch != ' ') current.Append(char.ToLowerInvariant(ch));
        }
        if (current.Length > 0) words.Add(current.ToString());
        var text = string.Join(' ', words).Replace("tresspass", "trespass", StringComparison.Ordinal);
        return text.Length == 0 ? "Crime" : char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];
    }

    // ---- JSON ---------------------------------------------------------------------------------

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.TryGetInt64(out var l) ? l : (long)Math.Round(v.GetDouble())
            : null;

    private static bool Bool(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>What is still owed to one jurisdiction (a faction or a power) in one system.</summary>
/// <param name="Unconfirmed">The part of the fine and bounty not confirmed yet.</param>
public sealed record CrimeStanding(
    string System, long Address, string Name, JurisdictionKind Kind, int Crimes, long Fine, long Bounty, long Unconfirmed,
    DateTimeOffset Last, string CrimeTypes);

/// <summary>What is still owed to one faction or power, over every system it holds crimes in.</summary>
/// <param name="Hostile">Whether any of the crimes made it hostile to you (4.5): its security shoots on sight.</param>
public sealed record JurisdictionStanding(
    string Name, JurisdictionKind Kind, int Crimes, long Fine, long Bounty, long Unconfirmed, bool Hostile,
    DateTimeOffset Last, IReadOnlyList<string> Systems);
