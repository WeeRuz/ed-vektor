using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Journal.Factions;

namespace EdVektor.App.ViewModels;

/// <summary>Which stretch of time BGS work is counted over.</summary>
public enum BgsPeriod { SinceTick, Day, Week, Cycle, All }

/// <summary>
/// Commander › Factions › BGS work: everything you did that moves a faction's influence, per system and faction, over a
/// period (since the daily tick, 24 hours, 7 days, this Powerplay week or all time). Each faction shows its influence the
/// last time you were there and how it moved over the period. The period and tick hour are saved.
/// </summary>
public sealed class BgsWorkViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly FactionsService _service;
    private readonly FactionsPrefs _prefs;
    private DateTimeOffset _since;

    public BgsWorkViewModel(FactionsService service, FactionsPrefs prefs)
    {
        _service = service;
        _prefs = prefs;
        Periods =
        [
            new("Since the tick", () => Period == BgsPeriod.SinceTick, () => Period = BgsPeriod.SinceTick),
            new("24 h", () => Period == BgsPeriod.Day, () => Period = BgsPeriod.Day),
            new("7 days", () => Period == BgsPeriod.Week, () => Period = BgsPeriod.Week),
            new("Powerplay week", () => Period == BgsPeriod.Cycle, () => Period = BgsPeriod.Cycle),
            new("All time", () => Period == BgsPeriod.All, () => Period = BgsPeriod.All),
        ];
        TickHours = [.. Enumerable.Range(0, 24).Select(h => $"{h:00}:00 UTC")];
        service.Changed += Rebuild;
        // The tick and the 24 hours move on by themselves: look again every minute.
        DispatcherTimer.Run(() => { RefreshPeriod(); return true; }, TimeSpan.FromMinutes(1));
        Rebuild();
    }

    public IReadOnlyList<SegmentChoice> Periods { get; }
    public IReadOnlyList<string> TickHours { get; }

    public BgsPeriod Period
    {
        get => _prefs.Period;
        set
        {
            if (_prefs.Period == value) return;
            _prefs.Period = value;
            _prefs.Save();
            Rebuild();
        }
    }

    public int TickHour
    {
        get => _prefs.TickHourUtc;
        set
        {
            value = Math.Clamp(value, 0, 23);
            if (_prefs.TickHourUtc == value) return;
            _prefs.TickHourUtc = value;
            _prefs.Save();
            Rebuild();
        }
    }

    public bool IsSinceTick => Period == BgsPeriod.SinceTick;

    public bool IsLoading => !_service.IsReady;
    public bool HasWork => !IsLoading && Systems.Count > 0;
    public bool HasNoWork => !IsLoading && Systems.Count == 0;

    public string SinceText { get; private set; } = "";
    public IReadOnlyList<BgsSystemCard> Systems { get; private set; } = [];

    public string InfluenceText { get; private set; } = "";
    public string InfluenceDetail { get; private set; } = "";
    public string CreditsText { get; private set; } = "";
    public string CreditsDetail { get; private set; } = "";
    public string WhereText { get; private set; } = "";
    public string WhereDetail { get; private set; } = "";
    public string HarmText { get; private set; } = "";
    public string HarmDetail { get; private set; } = "";
    public bool HasHarm { get; private set; }

    public string NoWorkText => Period == BgsPeriod.All
        ? "No BGS work in your journal yet. Missions, bounties, combat bonds, trade, data sales and crimes are counted for the factions they affect."
        : "No BGS work in this period. Pick a longer period to see earlier work.";

    /// <summary>Starts the period again when the clock has moved past a boundary (a new tick, another hour).</summary>
    public void RefreshPeriod()
    {
        if (!IsLoading && SinceOf(DateTimeOffset.UtcNow) != _since) Rebuild();
    }

    private DateTimeOffset SinceOf(DateTimeOffset now) => Period switch
    {
        BgsPeriod.SinceTick => BgsTime.LastTick(now, TickHour),
        // Whole minutes, so the minute timer only rebuilds when the window has really moved.
        BgsPeriod.Day => Minute(now.AddDays(-1)),
        BgsPeriod.Week => Minute(now.AddDays(-7)),
        BgsPeriod.Cycle => BgsTime.CycleStart(now),
        _ => DateTimeOffset.MinValue,
    };

    private static DateTimeOffset Minute(DateTimeOffset t) => new(t.Ticks - t.Ticks % TimeSpan.TicksPerMinute, t.Offset);

    private void Rebuild()
    {
        _since = SinceOf(DateTimeOffset.UtcNow);
        SinceText = Period == BgsPeriod.All ? "Counting everything in your journal"
            : $"Counting from {_since.ToLocalTime():ddd d MMM HH:mm} (your time)";
        if (IsLoading)
        {
            Systems = [];
        }
        else
        {
            var tracker = _service.Tracker;
            var since = _since;
            Systems = [.. BgsSummary.Since(tracker.Actions, since).Select(s => new BgsSystemCard(s, tracker, since))];
        }
        var factions = Systems.SelectMany(s => s.Factions).ToList();
        var plus = factions.Sum(f => f.Work.Influence);
        InfluenceText = (plus > 0 ? "+" : "") + plus.ToString("#,0", Inv);
        var missions = factions.Sum(f => f.Work.Totals.GetValueOrDefault(BgsKind.MissionInfluence).Times);
        InfluenceDetail = missions == 0 ? "No missions" : $"from {missions:#,0} mission {(missions == 1 ? "effect" : "effects")}";
        var credits = factions.Sum(f => f.Work.HelpingCredits);
        CreditsText = Format.CreditsShort(credits);
        CreditsDetail = "bounties, bonds, trade and data";
        WhereText = Systems.Count.ToString("#,0", Inv);
        WhereDetail = $"{(Systems.Count == 1 ? "system" : "systems")} · {factions.Count:#,0} {(factions.Count == 1 ? "faction" : "factions")}";
        var harm = factions.Sum(f => f.Work.Harm);
        HasHarm = harm > 0;
        HarmText = harm.ToString("#,0", Inv);
        HarmDetail = "failed missions, crimes, black market";
        foreach (var p in Periods) p.Refresh();
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>A system and the factions you worked for (or against) there.</summary>
public sealed class BgsSystemCard(SystemWork work, FactionsTracker tracker, DateTimeOffset since)
{
    public string System { get; } = work.System;
    public string LastText { get; } = $"Last {work.Last.ToLocalTime():yyyy-MM-dd HH:mm}";
    public IReadOnlyList<BgsFactionRow> Factions { get; } =
        [.. work.Factions.Select(f => new BgsFactionRow(f, tracker.InfluenceOf(work.SystemAddress, f.Faction, since)))];
}

/// <summary>One faction's work in a system, as chips, with its influence.</summary>
public sealed class BgsFactionRow
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public BgsFactionRow(FactionWork work, (double Latest, double? Change)? influence)
    {
        Work = work;
        Name = work.Faction;
        Chips = [.. BgsKinds.All.Where(work.Totals.ContainsKey).Select(k => new WorkChip(k, work.Totals[k]))];
        if (influence is { } inf)
        {
            InfluenceText = (inf.Latest * 100).ToString("0.0", Inv) + "%";
            if (inf.Change is { } ch && Math.Abs(ch) >= 0.0005)
            {
                ChangeText = (ch > 0 ? "▲ " : "▼ ") + Math.Abs(ch * 100).ToString("0.0", Inv);
                IsUp = ch > 0;
                IsDown = ch < 0;
            }
        }
    }

    public FactionWork Work { get; }
    public string Name { get; }
    public IReadOnlyList<WorkChip> Chips { get; }
    public string InfluenceText { get; } = "";
    public string ChangeText { get; } = "";
    public bool IsUp { get; }
    public bool IsDown { get; }
    public string InfluenceTip => InfluenceText.Length == 0
        ? "The game has not listed this faction's influence while you were there"
        : ChangeText.Length > 0
            ? "Influence the last time you were there, and how it moved over the period"
            : "Influence the last time you were there";
}

/// <summary>One kind of work for a faction: "Bounties 1.2M CR ×3", "Mission influence +5 ×2".</summary>
public sealed class WorkChip(BgsKind kind, BgsTotal total)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string Label { get; } = kind.Label();
    public string Value { get; } = kind switch
    {
        BgsKind.MissionInfluence => (total.Amount > 0 ? "+" : "") + total.Amount.ToString("#,0", Inv),
        _ when kind.IsCredits() => Format.CreditsShort(total.Amount),
        _ => total.Times.ToString("#,0", Inv),
    };
    public string TimesText { get; } = kind.IsCredits() || kind == BgsKind.MissionInfluence ? $"×{total.Times}" : "";
    public bool Helps { get; } = kind.Helps() && !(kind == BgsKind.MissionInfluence && total.Amount < 0);
    public bool Hurts => !Helps;
    public string Tip { get; } = kind switch
    {
        BgsKind.MissionInfluence => "The + of influence your missions gave (minus when they took some away), and how many missions",
        BgsKind.Trade => "Profit on sales at the faction's stations",
        BgsKind.BlackMarket => "Sales on the black market hurt the station's owner",
        BgsKind.MissionFailed => "Missions failed or abandoned",
        BgsKind.Murder => "Murders, counted against the faction",
        BgsKind.Crime => "Other crimes against the faction's law",
        _ => "Credits handed in to the faction, and how many times",
    };
}
