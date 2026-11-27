using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal.Factions;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Commander › Factions › Current system: the factions of the system you are in (influence, states, happiness and
/// your reputation), its wars and elections, and its Powerplay, as the game told it when you arrived.
/// </summary>
public sealed class FactionSystemViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly FactionsService _service;

    public FactionSystemViewModel(FactionsService service)
    {
        _service = service;
        service.Changed += Rebuild;
        Rebuild();
    }

    public bool IsLoading => !_service.IsReady;
    public bool HasSystem { get; private set; }
    public bool HasNoSystem => !IsLoading && !HasSystem;

    public string SystemName { get; private set; } = "";
    public string ArrivedText { get; private set; } = "";
    public IReadOnlyList<FactKeyValue> Facts { get; private set; } = [];

    public IReadOnlyList<SystemFactionRow> Factions { get; private set; } = [];
    public bool HasFactions => Factions.Count > 0;
    public bool HasNoFactions => HasSystem && Factions.Count == 0;

    public IReadOnlyList<ConflictRow> Conflicts { get; private set; } = [];
    public bool HasConflicts => Conflicts.Count > 0;
    public bool HasNoConflicts => Conflicts.Count == 0;

    public SystemPowerplay Power { get; private set; } = SystemPowerplay.Empty;

    private void Rebuild()
    {
        var c = IsLoading ? null : _service.Tracker.Current;
        HasSystem = c is not null;
        SystemName = c?.System ?? "";
        ArrivedText = c is null ? "" : $"As of {c.Time.ToLocalTime():yyyy-MM-dd HH:mm} · {Format.Ago(c.Time)}";
        Facts = c is null ? [] : FactsOf(c);
        Factions = c is null ? [] : [.. c.Factions
            .OrderByDescending(f => f.Influence)
            .Select(f => new SystemFactionRow(f, string.Equals(f.Name, c.ControllingFaction, StringComparison.OrdinalIgnoreCase)))];
        Conflicts = c is null ? [] : [.. c.Conflicts.Select(x => new ConflictRow(x))];
        Power = c is null ? SystemPowerplay.Empty : new SystemPowerplay(c);
        OnPropertyChanged(string.Empty);
    }

    private static List<FactKeyValue> FactsOf(SystemPolitics c)
    {
        var list = new List<FactKeyValue>();
        void Add(string k, string? v) { if (!string.IsNullOrWhiteSpace(v)) list.Add(new FactKeyValue(k, v)); }
        Add("Controlled by", c.ControllingFaction is { } f
            ? c.ControllingFactionState is { Length: > 0 } s && s != "None" ? $"{f} · {State(s)}" : f
            : null);
        Add("Allegiance", c.Allegiance);
        Add("Government", c.Government);
        Add("Economy", c.SecondEconomy is { Length: > 0 } second && second != "None" ? $"{c.Economy} · {second}" : c.Economy);
        Add("Security", c.Security);
        Add("Population", c.Population > 0 ? c.Population.ToString("#,0", Inv) : "Unpopulated");
        return list;
    }

    /// <summary>"CivilUnrest" → "Civil unrest", "PublicHoliday" → "Public holiday".</summary>
    internal static string State(string state)
    {
        if (state.Length == 0) return state;
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < state.Length; i++)
        {
            var ch = state[i];
            if (i > 0 && char.IsUpper(ch)) sb.Append(' ').Append(char.ToLowerInvariant(ch));
            else sb.Append(ch);
        }
        return sb.ToString();
    }
}

/// <summary>A label and its value in a facts list.</summary>
public sealed record FactKeyValue(string Key, string Value);

/// <summary>A state on a faction: active, pending (coming) or recovering (going).</summary>
public sealed record StateChip(string Text, bool IsActive, bool IsPending, bool IsRecovering, string Tip);

/// <summary>One faction in the current system.</summary>
public sealed class SystemFactionRow
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public SystemFactionRow(SystemFaction f, bool controls)
    {
        Name = f.Name;
        IsControlling = controls;
        Influence = f.Influence;
        InfluenceText = (f.Influence * 100).ToString("0.0", Inv) + "%";
        Detail = string.Join(" · ", new[] { f.Government, f.Allegiance, f.Happiness }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var chips = new List<StateChip>();
        chips.AddRange(f.ActiveStates.Select(s => new StateChip(FactionSystemViewModel.State(s), true, false, false, "Active now")));
        chips.AddRange(f.PendingStates.Select(s => new StateChip(FactionSystemViewModel.State(s.State), false, true, false, "Pending: coming next")));
        chips.AddRange(f.RecoveringStates.Select(s => new StateChip(FactionSystemViewModel.State(s.State), false, false, true, "Recovering: on its way out")));
        if (chips.Count == 0 && f.State is { Length: > 0 } st && st != "None")
            chips.Add(new StateChip(FactionSystemViewModel.State(st), true, false, false, "Active now"));
        States = chips;
        Reputation = Rep.Of(f.MyReputation);
    }

    public string Name { get; }
    public bool IsControlling { get; }
    public double Influence { get; }
    public string InfluenceText { get; }
    public string Detail { get; }
    public IReadOnlyList<StateChip> States { get; }
    public bool HasStates => States.Count > 0;
    public Rep Reputation { get; }
}

/// <summary>Your reputation with a faction or superpower, ready to show: the number, the standing and the meter.</summary>
public sealed class Rep
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private Rep(double? value)
    {
        Value = value;
        Standing = value is { } v ? BgsTime.Standing(v) : "Unknown";
        ValueText = value is { } x ? (x > 0 ? "+" : "") + x.ToString("0.0", Inv) : "–";
        Meter = (value ?? 0) / 100.0;
    }

    public static Rep Of(double? value) => new(value);

    public double? Value { get; }
    public string Standing { get; }
    public string ValueText { get; }
    public double Meter { get; }
    public bool IsGood => Value >= 35;
    public bool IsWarm => Value is >= 4 and < 35;
    public bool IsBad => Value <= -35;
}

/// <summary>A war, civil war or election, with the days won by each side.</summary>
public sealed class ConflictRow(FactionConflict c)
{
    public string Kind { get; } = c.WarType.ToLowerInvariant() switch
    {
        "election" => "Election",
        "civilwar" => "Civil war",
        _ => "War",
    };
    public string Status { get; } = c.Status.Length == 0 ? "" : c.Status.ToLowerInvariant() == "pending" ? "Pending" : "Active";
    public string Faction1 { get; } = c.Faction1.Name;
    public string Faction2 { get; } = c.Faction2.Name;
    public string Score { get; } = $"{c.Faction1.WonDays} – {c.Faction2.WonDays}";
    public string Stake1 { get; } = c.Faction1.Stake.Length > 0 ? "Stake: " + c.Faction1.Stake : "Nothing at stake";
    public string Stake2 { get; } = c.Faction2.Stake.Length > 0 ? "Stake: " + c.Faction2.Stake : "Nothing at stake";
    public bool Leads1 { get; } = c.Faction1.WonDays > c.Faction2.WonDays;
    public bool Leads2 { get; } = c.Faction2.WonDays > c.Faction1.WonDays;
}

/// <summary>The Powerplay of a system: who controls it, its state and its progress.</summary>
public sealed class SystemPowerplay
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static readonly SystemPowerplay Empty = new(null);

    public SystemPowerplay(SystemPolitics? c)
    {
        if (c is null) return;
        HasAny = c.ControllingPower is not null || c.Powers.Count > 0 || c.PowerplayState is not null;
        Controlling = c.ControllingPower ?? (c.Powers.Count > 0 ? "Nobody yet" : "");
        StateText = c.PowerplayState is { Length: > 0 } s ? FactionSystemViewModel.State(s) : "";
        PowersText = c.Powers.Count == 0 ? "" : string.Join(", ", c.Powers);
        HasProgress = c.ControlProgress is not null;
        Progress = Math.Clamp(c.ControlProgress ?? 0, 0, 1);
        ProgressText = c.ControlProgress is { } p ? (p * 100).ToString("0.#", Inv) + "%" : "";
        ReinforcementText = c.Reinforcement is { } r ? r.ToString("#,0", Inv) : "";
        UnderminingText = c.Undermining is { } u ? u.ToString("#,0", Inv) : "";
        HasBalance = c.Reinforcement is not null || c.Undermining is not null;
        Conflicts = [.. c.PowerConflicts.OrderByDescending(x => x.Progress)
            .Select(x => new PowerConflictRow(x.Power, Math.Clamp(x.Progress, 0, 1), (x.Progress * 100).ToString("0.#", Inv) + "%"))];
    }

    public bool HasAny { get; }
    public bool HasNone => !HasAny;
    public string Controlling { get; } = "";
    public string StateText { get; } = "";
    public bool HasState => StateText.Length > 0;
    public string PowersText { get; } = "";
    public bool HasPowers => PowersText.Length > 0;
    public bool HasProgress { get; }
    public double Progress { get; }
    public string ProgressText { get; } = "";
    public bool HasBalance { get; }
    public string ReinforcementText { get; } = "";
    public string UnderminingText { get; } = "";
    public IReadOnlyList<PowerConflictRow> Conflicts { get; } = [];
    public bool HasConflicts => Conflicts.Count > 0;
}

public sealed record PowerConflictRow(string Power, double Progress, string ProgressText);
