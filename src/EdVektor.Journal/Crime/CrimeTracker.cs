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

/// <summary>
/// One crime the game wrote a <c>CommitCrime</c> for: where, against whom, and the fine or bounty it gave.
/// <see cref="Power"/> is the crime's own power when the journal names one (Law and Disorder ties crimes to the
/// power too), else the power that controlled the system when you were there.
/// </summary>
public sealed class CrimeEntry
{
    public DateTimeOffset Time { get; init; }
    public string System { get; init; } = "";
    public long Address { get; init; }
    public string Faction { get; init; } = "";
    public string? Power { get; init; }
    public string CrimeType { get; init; } = "";
    public string CrimeText { get; init; } = "";
    public string? Victim { get; init; }
    public long Fine { get; init; }
    public long Bounty { get; init; }
    public CrimeStatus Status { get; internal set; }
    public DateTimeOffset? SettledAt { get; internal set; }
    /// <summary>How it was settled: "Paid fines", "Paid bounties", "Not wanted on arrival" …</summary>
    public string? SettledHow { get; internal set; }

    public bool IsOutstanding => Status == CrimeStatus.Outstanding;
}

/// <summary>A payment of fines or bounties (PayFines, PayBounties, PayLegacyFines).</summary>
/// <param name="Kind">"Fines", "Bounties" or "Legacy fines".</param>
/// <param name="Faction">The faction paid, null when everything was paid at once.</param>
public sealed record CrimePayment(DateTimeOffset Time, string Kind, string? Faction, long Amount, string System);

/// <summary>One number from the game's Statistics event, under its own key (e.g. "Total_Fines").</summary>
public sealed record CrimeStat(string Key, long Value);

/// <summary>
/// Commander › Crime: every crime you committed with the fine or bounty it gave, per system and faction, what you
/// paid off, whether the game said you were wanted when you arrived in a system, and the Crime and Smuggling
/// statistics the game writes when it starts. Law and Disorder (4.5) changed the crime system; the events here are
/// the ones the journal had before it, read with care for fields that may be new.
/// </summary>
public sealed class CrimeTracker
{
    /// <summary>The events this tracker reads.</summary>
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "Location", "FSDJump", "CarrierJump", "CommitCrime", "PayFines", "PayBounties", "PayLegacyFines", "Statistics",
    };

    private readonly List<CrimeEntry> _crimes = [];
    private readonly List<CrimePayment> _payments = [];
    private string _system = "";
    private long _address;
    private string? _controllingPower;

    /// <summary>Every crime, oldest first.</summary>
    public IReadOnlyList<CrimeEntry> Crimes => _crimes;

    /// <summary>Every payment of fines or bounties, oldest first.</summary>
    public IReadOnlyList<CrimePayment> Payments => _payments;

    /// <summary>The system you are in (from the last arrival).</summary>
    public string System => _system;

    /// <summary>Whether the game said you are wanted in the system you are in; null before the first arrival.</summary>
    public bool? WantedHere { get; private set; }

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
                Arrive(timestamp, e);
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

    /// <summary>What is still owed, per system and faction: biggest bounty first.</summary>
    public IReadOnlyList<CrimeStanding> Outstanding() =>
    [
        .. _crimes.Where(c => c.IsOutstanding)
            .GroupBy(c => (c.Address, c.System, c.Faction))
            .Select(g => new CrimeStanding(
                g.Key.System, g.Key.Address, g.Key.Faction,
                g.Select(c => c.Power).LastOrDefault(p => !string.IsNullOrEmpty(p)),
                g.Count(), g.Sum(c => c.Fine), g.Sum(c => c.Bounty), g.Max(c => c.Time),
                string.Join(", ", g.Select(c => c.CrimeText).Distinct())))
            .OrderByDescending(s => s.Bounty).ThenByDescending(s => s.Fine).ThenByDescending(s => s.Last),
    ];

    // ---- Events -------------------------------------------------------------------------------

    private void Arrive(DateTimeOffset time, JsonElement e)
    {
        _system = Str(e, "StarSystem") ?? _system;
        _address = Long(e, "SystemAddress") ?? _address;
        _controllingPower = Str(e, "ControllingPower");
        var wanted = e.TryGetProperty("Wanted", out var w) && w.ValueKind == JsonValueKind.True;
        WantedHere = wanted;
        if (wanted || _address == 0) return;
        // The game says you are not wanted here: bounties from earlier crimes in this system are gone (claimed when
        // you died, cleared, or expired) even though the journal did not say how.
        foreach (var c in _crimes.Where(c => c.IsOutstanding && c.Bounty > 0 && c.Address == _address && c.Time < time))
            Settle(c, CrimeStatus.Cleared, time, "Not wanted on arrival");
    }

    private void Commit(DateTimeOffset time, JsonElement e)
    {
        var type = Str(e, "CrimeType") ?? "";
        _crimes.Add(new CrimeEntry
        {
            Time = time,
            System = Str(e, "StarSystem") ?? _system,
            Address = Long(e, "SystemAddress") ?? _address,
            Faction = Str(e, "Faction_Localised") ?? Str(e, "Faction") ?? "",
            Power = Str(e, "Power") ?? _controllingPower,
            CrimeType = type,
            CrimeText = Str(e, "CrimeType_Localised") ?? CrimeName(type),
            Victim = Str(e, "Victim_Localised") ?? Str(e, "Victim"),
            Fine = Long(e, "Fine") ?? 0,
            Bounty = Long(e, "Bounty") ?? 0,
        });
    }

    private void Pay(DateTimeOffset time, JsonElement e, string kind, Func<CrimeEntry, bool> applies)
    {
        var all = Bool(e, "AllFines");
        var faction = all ? null : Str(e, "Faction_Localised") ?? Str(e, "Faction");
        if (faction is { Length: 0 }) faction = null;
        _payments.Add(new CrimePayment(time, kind, faction, Long(e, "Amount") ?? 0, _system));
        foreach (var c in _crimes.Where(c => c.IsOutstanding && applies(c)
                     && (faction is null || string.Equals(c.Faction, faction, StringComparison.OrdinalIgnoreCase))))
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

/// <summary>What is still owed to one faction in one system.</summary>
public sealed record CrimeStanding(
    string System, long Address, string Faction, string? Power, int Crimes, long Fine, long Bounty, DateTimeOffset Last, string CrimeTypes);
