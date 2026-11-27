using System.Globalization;
using System.Text;
using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>How a mission ended.</summary>
public enum MissionOutcome { Completed, Failed, Abandoned }

/// <summary>A mission you have taken and not yet handed in, failed or abandoned.</summary>
public sealed class Mission
{
    public long Id { get; init; }

    /// <summary>The journal's symbol, e.g. "Mission_MassacreWing".</summary>
    public string Name { get; init; } = "";

    /// <summary>The title the game shows, e.g. "Kill Pirates: 24 left".</summary>
    public string Title { get; set; } = "";
    public string Faction { get; set; } = "";
    public DateTimeOffset Accepted { get; set; }
    public DateTimeOffset? Expiry { get; set; }
    public long Reward { get; set; }
    public bool Wing { get; set; }
    public string? Influence { get; set; }
    public string? Reputation { get; set; }

    /// <summary>Where you took it.</summary>
    public string? SourceSystem { get; set; }
    public string? SourceStation { get; set; }

    public string? DestinationSystem { get; set; }
    public string? DestinationStation { get; set; }
    public string? DestinationSettlement { get; set; }

    public string? TargetFaction { get; set; }
    public string? TargetType { get; set; }
    public string? Target { get; set; }
    public int KillCount { get; set; }
    public int Kills { get; set; }

    public string? Commodity { get; set; }
    public int Count { get; set; }

    public int PassengerCount { get; set; }
    public string? PassengerType { get; set; }
    public bool PassengerVips { get; set; }
    public bool PassengerWanted { get; set; }

    /// <summary>Cargo deliveries the depot has counted (wing and collect missions).</summary>
    public int CargoDelivered { get; set; }
    public int CargoTotal { get; set; }

    /// <summary>Done: the game has sent you back to hand it in.</summary>
    public bool Redirected { get; set; }

    /// <summary>Only known from the list the game gives at start (taken before the journal files you have).</summary>
    public bool DetailsUnknown { get; set; }

    public bool IsMassacre => KillCount > 0 && Name.Contains("massacre", StringComparison.OrdinalIgnoreCase);
    public int KillsRemaining => Math.Max(0, KillCount - Kills);

    /// <summary>Ready to hand in.</summary>
    public bool IsDone => Redirected || (IsMassacre && KillsRemaining == 0);

    public bool IsPassenger => PassengerCount > 0;
}

/// <summary>A mission that ended: handed in, failed or abandoned.</summary>
/// <param name="Reward">Paid on completion (with a donation mission: minus what you gave); minus the fine on a fail.</param>
/// <param name="Extras">What else it gave: materials, commodities and permits, as "3 × Gold".</param>
/// <param name="Influence">The issuing faction's influence effect ("+++"), when the journal says.</param>
/// <param name="Reputation">Your reputation change with it ("++").</param>
public sealed record MissionRecord(
    long Id,
    string Title,
    string Faction,
    MissionOutcome Outcome,
    long Reward,
    DateTimeOffset Time,
    string? System,
    string? Station,
    string? DestinationSystem,
    IReadOnlyList<string> Extras,
    string? Influence,
    string? Reputation);

/// <summary>One issuing faction's share of a massacre stack.</summary>
public sealed record StackGiver(string Faction, int Missions, int KillsNeeded, int KillsDone, long Reward)
{
    public bool IsDone => KillsDone >= KillsNeeded;
}

/// <summary>All the massacre missions against one target faction.</summary>
/// <param name="KillsTotal">A kill counts once for every issuing faction, so the stack takes as many kills as the largest giver's need.</param>
public sealed record MassacreStack(
    string TargetFaction,
    string? TargetSystem,
    string? TargetType,
    IReadOnlyList<StackGiver> Givers,
    int Missions,
    long TotalReward,
    int KillsTotal,
    int KillsRemaining)
{
    public int KillsDone => KillsTotal - KillsRemaining;
    public bool IsDone => KillsRemaining == 0;
}

/// <summary>Something worth an alert that just happened to a mission.</summary>
public enum MissionNoticeKind
{
    /// <summary>The objective is done (redirected): go back and hand it in.</summary>
    ObjectiveDone,
    /// <summary>A massacre mission has all its kills.</summary>
    MassacreMissionDone,
    /// <summary>Every mission against a target faction has all its kills.</summary>
    MassacreStackDone,
}

public sealed record MissionNotice(MissionNoticeKind Kind, Mission? Mission, MassacreStack? Stack, DateTimeOffset Time);

/// <summary>
/// Follows your missions from the journal: those you have, what is left of them, the massacre stacks and every mission
/// that ended. The game lists the missions you have at every start (<c>Missions</c>), which corrects what the journal
/// lost in between (expired while away, journals deleted). Feed it the whole history, oldest first, then live lines.
/// </summary>
/// <remarks>Not thread-safe; one thread at a time.</remarks>
public sealed class MissionTracker
{
    /// <summary>The game takes at most this many missions at once.</summary>
    public const int MaxActive = 20;

    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "Missions", "MissionAccepted", "MissionCompleted", "MissionFailed", "MissionAbandoned", "MissionRedirected",
        "Bounty", "CargoDepot", "Location", "FSDJump", "CarrierJump", "Docked", "Undocked",
    };

    private readonly Dictionary<long, Mission> _active = [];
    private readonly List<MissionRecord> _history = [];
    private readonly HashSet<long> _ended = [];
    private readonly List<MissionNotice> _notices = [];
    private string? _system;
    private string? _station;

    /// <summary>The missions you have, by mission id.</summary>
    public IReadOnlyDictionary<long, Mission> Active => _active;

    /// <summary>Every mission that ended, oldest first.</summary>
    public IReadOnlyList<MissionRecord> History => _history;

    /// <summary>Where you are (for where a mission was taken).</summary>
    public string? System => _system;
    public string? Station => _station;

    /// <summary>What happened since the last call that is worth telling. Read once; the list is emptied.</summary>
    public IReadOnlyList<MissionNotice> TakeNotices()
    {
        if (_notices.Count == 0) return [];
        var list = _notices.ToList();
        _notices.Clear();
        return list;
    }

    /// <summary>Takes one journal event; true when it changed something.</summary>
    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        switch (eventName)
        {
            case "Location":
                _system = Str(e, "StarSystem") ?? _system;
                _station = Bool(e, "Docked") ? Str(e, "StationName") : null;
                return false;
            case "FSDJump":
            case "CarrierJump":
                _system = Str(e, "StarSystem") ?? _system;
                if (eventName == "FSDJump") _station = null;
                return false;
            case "Docked":
                _system = Str(e, "StarSystem") ?? _system;
                _station = Str(e, "StationName");
                return false;
            case "Undocked":
                _station = null;
                return false;
            case "Missions":
                return Snapshot(e, timestamp);
            case "MissionAccepted":
                return Accepted(e, timestamp);
            case "MissionCompleted":
                return Completed(e, timestamp);
            case "MissionFailed":
                return Ended(e, MissionOutcome.Failed, timestamp);
            case "MissionAbandoned":
                return Ended(e, MissionOutcome.Abandoned, timestamp);
            case "MissionRedirected":
                return Redirected(e, timestamp);
            case "Bounty":
                return Bounty(e, timestamp);
            case "CargoDepot":
                return Depot(e);
        }
        return false;
    }

    /// <summary>The massacre stacks, the richest first.</summary>
    public IReadOnlyList<MassacreStack> MassacreStacks() =>
        [.. _active.Values.Where(m => m.IsMassacre)
            .GroupBy(m => m.TargetFaction ?? "Unknown", StringComparer.OrdinalIgnoreCase)
            .Select(Stack)
            .OrderByDescending(s => s.TotalReward)];

    private static MassacreStack Stack(IGrouping<string, Mission> missions)
    {
        var givers = missions
            .GroupBy(m => m.Faction, StringComparer.OrdinalIgnoreCase)
            .Select(g => new StackGiver(g.First().Faction, g.Count(), g.Sum(m => m.KillCount),
                g.Sum(m => Math.Min(m.Kills, m.KillCount)), g.Sum(m => m.Reward)))
            .OrderByDescending(g => g.KillsNeeded)
            .ThenBy(g => g.Faction, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var first = missions.OrderBy(m => m.Accepted).First();
        return new MassacreStack(
            missions.Key,
            missions.Select(m => m.DestinationSystem).FirstOrDefault(s => !string.IsNullOrEmpty(s)),
            first.TargetType,
            givers,
            missions.Count(),
            missions.Sum(m => m.Reward),
            givers.Count == 0 ? 0 : givers.Max(g => g.KillsNeeded),
            givers.Count == 0 ? 0 : givers.Max(g => g.KillsNeeded - g.KillsDone));
    }

    // ---- Events ----------------------------------------------------------------------------

    /// <summary>The list the game gives at start: drops what is gone, adds what the journal did not show.</summary>
    private bool Snapshot(JsonElement e, DateTimeOffset now)
    {
        var listed = new HashSet<long>();
        foreach (var (list, done) in new[] { ("Active", false), ("Complete", true) })
        {
            foreach (var s in Items(e, list))
            {
                if (Long(s, "MissionID") is not { } id) continue;
                listed.Add(id);
                if (!_active.TryGetValue(id, out var m))
                {
                    var name = Str(s, "Name") ?? "";
                    m = new Mission { Id = id, Name = name, Title = Humanize(name), Accepted = now, DetailsUnknown = true };
                    _active[id] = m;
                }
                if (Long(s, "Expires") is { } left and > 0) m.Expiry = now.AddSeconds(left);
                if (done) m.Redirected = true;
            }
        }
        foreach (var s in Items(e, "Failed"))
        {
            if (Long(s, "MissionID") is not { } id || !_active.TryGetValue(id, out var m)) continue;
            Record(m, MissionOutcome.Failed, 0, now, [], null, null, Str(s, "Name"));
        }
        foreach (var id in _active.Keys.Where(id => !listed.Contains(id)).ToList()) _active.Remove(id);
        return true;
    }

    private bool Accepted(JsonElement e, DateTimeOffset ts)
    {
        if (Long(e, "MissionID") is not { } id) return false;
        var name = Str(e, "Name") ?? "";
        var count = Int(e, "Count");
        _active[id] = new Mission
        {
            Id = id,
            Name = name,
            Title = Str(e, "LocalisedName") is { Length: > 0 } t ? t : Humanize(name),
            Faction = Str(e, "Faction") ?? "",
            Accepted = ts,
            Expiry = Str(e, "Expiry") is { } x && DateTimeOffset.TryParse(x, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var exp) ? exp : null,
            Reward = Long(e, "Reward") ?? 0,
            Wing = Bool(e, "Wing"),
            Influence = Str(e, "Influence"),
            Reputation = Str(e, "Reputation"),
            SourceSystem = _system,
            SourceStation = _station,
            DestinationSystem = Str(e, "DestinationSystem"),
            DestinationStation = Str(e, "DestinationStation"),
            DestinationSettlement = Str(e, "DestinationSettlement"),
            TargetFaction = Str(e, "TargetFaction"),
            TargetType = Localised(e, "TargetType"),
            Target = Localised(e, "Target"),
            KillCount = Int(e, "KillCount"),
            Commodity = Localised(e, "Commodity"),
            Count = count,
            CargoTotal = count,
            PassengerCount = Int(e, "PassengerCount"),
            PassengerType = Str(e, "PassengerType"),
            PassengerVips = Bool(e, "PassengerVIPs"),
            PassengerWanted = Bool(e, "PassengerWanted"),
        };
        _ended.Remove(id);
        return true;
    }

    private bool Completed(JsonElement e, DateTimeOffset ts)
    {
        if (Long(e, "MissionID") is not { } id) return false;
        _active.TryGetValue(id, out var m);
        var reward = (Long(e, "Reward") ?? 0) - (Long(e, "Donated") ?? 0);
        var extras = new List<string>();
        foreach (var c in Items(e, "CommodityReward"))
            extras.Add($"{Math.Max(1, Int(c, "Count"))} × {Localised(c, "Name") ?? "commodity"}");
        foreach (var c in Items(e, "MaterialsReward"))
            extras.Add($"{Math.Max(1, Int(c, "Count"))} × {Localised(c, "Name") ?? "material"}");
        foreach (var p in Items(e, "PermitsAwarded"))
            if (p.ValueKind == JsonValueKind.String && p.GetString() is { Length: > 0 } permit) extras.Add($"Permit: {permit}");
        var faction = Str(e, "Faction") ?? m?.Faction ?? "";
        string? influence = null, reputation = null;
        foreach (var f in Items(e, "FactionEffects"))
        {
            if (!string.Equals(Str(f, "Faction"), faction, StringComparison.OrdinalIgnoreCase)) continue;
            reputation = Str(f, "Reputation") is { Length: > 0 } r ? r : null;
            influence = Items(f, "Influence").Select(i => Str(i, "Influence")).FirstOrDefault(i => !string.IsNullOrEmpty(i));
        }
        m ??= new Mission { Id = id, Name = Str(e, "Name") ?? "", Faction = faction, DestinationSystem = Str(e, "DestinationSystem") };
        m.Faction = faction;
        Record(m, MissionOutcome.Completed, reward, ts, extras, influence ?? m.Influence, reputation ?? m.Reputation,
            Str(e, "LocalisedName"));
        return true;
    }

    private bool Ended(JsonElement e, MissionOutcome outcome, DateTimeOffset ts)
    {
        if (Long(e, "MissionID") is not { } id) return false;
        var m = _active.GetValueOrDefault(id) ?? new Mission { Id = id, Name = Str(e, "Name") ?? "" };
        Record(m, outcome, -(Long(e, "Fine") ?? 0), ts, [], null, null, Str(e, "LocalisedName"));
        return true;
    }

    private void Record(Mission m, MissionOutcome outcome, long reward, DateTimeOffset ts, IReadOnlyList<string> extras,
        string? influence, string? reputation, string? title)
    {
        _active.Remove(m.Id);
        // The game can write an end twice (a fail at expiry and again in the start list).
        if (!_ended.Add(m.Id)) return;
        var shownTitle = title is { Length: > 0 } && !title.StartsWith("Mission_", StringComparison.OrdinalIgnoreCase) ? title
            : m.Title is { Length: > 0 } ? m.Title
            : Humanize(title ?? m.Name);
        _history.Add(new MissionRecord(m.Id, shownTitle, m.Faction, outcome, reward, ts, _system, _station,
            m.DestinationSystem, extras, influence, reputation));
    }

    private bool Redirected(JsonElement e, DateTimeOffset ts)
    {
        if (Long(e, "MissionID") is not { } id || !_active.TryGetValue(id, out var m)) return false;
        var wasDone = m.IsDone;
        m.Redirected = true;
        if (Str(e, "NewDestinationSystem") is { Length: > 0 } sys) m.DestinationSystem = sys;
        if (Str(e, "NewDestinationStation") is { Length: > 0 } st) m.DestinationStation = st;
        if (m.KillCount > 0) m.Kills = m.KillCount;
        // A massacre mission already told as done by its kills is not told again.
        if (!wasDone) _notices.Add(new MissionNotice(MissionNoticeKind.ObjectiveDone, m, null, ts));
        return true;
    }

    /// <summary>
    /// A kill counts once for each issuing faction: of every faction with an unfinished massacre mission against the
    /// victim's faction, its oldest such mission gets the kill.
    /// </summary>
    private bool Bounty(JsonElement e, DateTimeOffset ts)
    {
        if (Str(e, "VictimFaction") is not { Length: > 0 } victim) return false;
        var credited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        var stacksBefore = new HashSet<string>(MassacreStacks().Where(s => !s.IsDone).Select(s => s.TargetFaction),
            StringComparer.OrdinalIgnoreCase);
        foreach (var m in _active.Values
                     .Where(m => m.IsMassacre && !m.IsDone && string.Equals(m.TargetFaction, victim, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(m => m.Accepted).ThenBy(m => m.Id))
        {
            if (!credited.Add(m.Faction)) continue;
            m.Kills++;
            changed = true;
            if (m.KillsRemaining == 0) _notices.Add(new MissionNotice(MissionNoticeKind.MassacreMissionDone, m, null, ts));
        }
        if (!changed) return false;
        foreach (var s in MassacreStacks().Where(s => s.IsDone && stacksBefore.Contains(s.TargetFaction)))
            _notices.Add(new MissionNotice(MissionNoticeKind.MassacreStackDone, null, s, ts));
        return true;
    }

    private bool Depot(JsonElement e)
    {
        if (Long(e, "MissionID") is not { } id || !_active.TryGetValue(id, out var m)) return false;
        m.CargoDelivered = Int(e, "ItemsDelivered");
        if (Int(e, "TotalItemsToDeliver") is > 0 and var total) m.CargoTotal = total;
        return true;
    }

    // ---- Names -----------------------------------------------------------------------------

    /// <summary>"Mission_MassacreWing_name" → "Massacre Wing" (for missions known only by their symbol).</summary>
    public static string Humanize(string symbol)
    {
        var s = symbol.Trim().TrimStart('$').TrimEnd(';');
        if (s.StartsWith("Mission_", StringComparison.OrdinalIgnoreCase)) s = s[8..];
        if (s.EndsWith("_name", StringComparison.OrdinalIgnoreCase)) s = s[..^5];
        var sb = new StringBuilder();
        foreach (var part in s.Split('_', StringSplitOptions.RemoveEmptyEntries))
        {
            for (var i = 0; i < part.Length; i++)
            {
                var c = part[i];
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(part[i - 1])) sb.Append(' ');
                sb.Append(c);
            }
            sb.Append(' ');
        }
        var text = sb.ToString().Trim();
        return text.Length == 0 ? "Mission" : char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>The field's "_Localised" text, else its value with "$…_Name;" taken off.</summary>
    private static string? Localised(JsonElement e, string name)
    {
        if (Str(e, name + "_Localised") is { Length: > 0 } loc) return loc;
        if (Str(e, name) is not { Length: > 0 } raw) return null;
        if (!raw.StartsWith('$')) return raw;
        var s = raw.TrimStart('$').TrimEnd(';');
        if (s.EndsWith("_Name", StringComparison.OrdinalIgnoreCase)) s = s[..^5];
        var tag = s.LastIndexOf('_');
        if (tag >= 0 && s.StartsWith("MissionUtil", StringComparison.OrdinalIgnoreCase)) s = s[(tag + 1)..];
        return Humanize(s);
    }

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? (v.TryGetInt64(out var l) ? l : (long)Math.Round(v.GetDouble())) : null;

    private static int Int(JsonElement e, string name) => (int)Math.Clamp(Long(e, name) ?? 0, int.MinValue, int.MaxValue);
}
