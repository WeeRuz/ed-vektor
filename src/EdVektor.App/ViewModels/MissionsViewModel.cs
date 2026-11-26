using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>How the active missions are ordered.</summary>
public enum MissionSort { Expires, Reward, Destination, Faction }

/// <summary>Which ended missions History shows.</summary>
public enum MissionHistoryFilter { All, Completed, Failed, Abandoned }

/// <summary>
/// Commander › Missions and its tabs: Active (the missions you have), Massacre (kills left per stack) and History
/// (every mission that ended). The sort, the open rows and the history filter are saved between runs.
/// </summary>
public sealed class MissionsViewModel : ObservableObject, IPageTabs
{
    public const string ActiveTab = "active";
    public const string MassacreTab = "massacre";
    public const string HistoryTab = "history";
    private const string StateFile = "missions.json";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly MissionService _missions;
    private readonly SettingsStore? _settings;
    private readonly HashSet<long> _open;
    private PageTabViewModel _tab;
    private MissionSort _sort;
    private MissionHistoryFilter _filter;

    public MissionsViewModel(MissionService missions, SettingsStore? settings = null)
    {
        _missions = missions;
        _settings = settings;
        var saved = SavedState.Load<Saved>(StateFile);
        _sort = saved?.Sort ?? MissionSort.Expires;
        _filter = saved?.Filter ?? MissionHistoryFilter.All;
        _open = [.. saved?.Open ?? []];
        Tabs =
        [
            new(ActiveTab, "Active", "The missions you have: where to go, what is left, what they pay and when they expire.", Select),
            new(MassacreTab, "Massacre", "Your massacre stacks: kills left against each target faction, and who gave the missions.", Select),
            new(HistoryTab, "History", "Every mission you handed in, failed or abandoned, and what it paid.", Select),
        ];
        var tab = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Missions));
        _tab = Tabs.FirstOrDefault(t => t.Key == tab) ?? Tabs[0];
        _tab.IsSelected = true;
        Sorts =
        [
            new("Expires", () => Sort == MissionSort.Expires, () => Sort = MissionSort.Expires),
            new("Reward", () => Sort == MissionSort.Reward, () => Sort = MissionSort.Reward),
            new("Destination", () => Sort == MissionSort.Destination, () => Sort = MissionSort.Destination),
            new("Faction", () => Sort == MissionSort.Faction, () => Sort = MissionSort.Faction),
        ];
        Filters =
        [
            new("All", () => Filter == MissionHistoryFilter.All, () => Filter = MissionHistoryFilter.All),
            new("Completed", () => Filter == MissionHistoryFilter.Completed, () => Filter = MissionHistoryFilter.Completed),
            new("Failed", () => Filter == MissionHistoryFilter.Failed, () => Filter = MissionHistoryFilter.Failed),
            new("Abandoned", () => Filter == MissionHistoryFilter.Abandoned, () => Filter = MissionHistoryFilter.Abandoned),
        ];
        missions.Changed += Rebuild;
        Rebuild();
        // Time left runs down while the page is up.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timer.Tick += (_, _) => Tick();
        timer.Start();
    }

    private sealed record Saved(MissionSort Sort, MissionHistoryFilter Filter, long[]? Open);

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public bool IsActiveTab => _tab.Key == ActiveTab;
    public bool IsMassacreTab => _tab.Key == MassacreTab;
    public bool IsHistoryTab => _tab.Key == HistoryTab;

    public bool IsLoading => !_missions.IsReady;

    // ---- Active ----------------------------------------------------------------------------

    public ObservableCollection<MissionRow> Active { get; } = [];
    public IReadOnlyList<SegmentChoice> Sorts { get; }

    public MissionSort Sort
    {
        get => _sort;
        set
        {
            if (!Set(ref _sort, value)) return;
            Save();
            Rebuild();
        }
    }

    public bool HasActive => !IsLoading && Active.Count > 0;
    public bool HasNoActive => !IsLoading && Active.Count == 0;

    public string ActiveCountText { get; private set; } = "";
    public string ActiveCountDetail { get; private set; } = "";
    public string RewardsText { get; private set; } = "";
    public string RewardsDetail { get; private set; } = "";
    public string ReadyText { get; private set; } = "";
    public string ReadyDetail { get; private set; } = "";
    public string NextExpiryText { get; private set; } = "";
    public string NextExpiryDetail { get; private set; } = "";
    public bool IsNextExpirySoon { get; private set; }

    // ---- Massacre --------------------------------------------------------------------------

    public ObservableCollection<MassacreStackRow> Stacks { get; } = [];
    public bool HasStacks => !IsLoading && Stacks.Count > 0;
    public bool HasNoStacks => !IsLoading && Stacks.Count == 0;

    // ---- History ---------------------------------------------------------------------------

    public ObservableCollection<MissionRecordRow> History { get; } = [];
    public IReadOnlyList<SegmentChoice> Filters { get; }

    public MissionHistoryFilter Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value)) return;
            Save();
            Rebuild();
        }
    }

    public bool HasHistory => !IsLoading && History.Count > 0;
    public bool HasNoHistory => !IsLoading && History.Count == 0;
    public string NoHistoryText => _missions.Tracker.History.Count == 0
        ? "No missions ended yet. Every mission you hand in, fail or abandon shows up here."
        : "None of your missions ended that way.";

    public string CompletedText { get; private set; } = "";
    public string CompletedDetail { get; private set; } = "";
    public string EarnedText { get; private set; } = "";
    public string EarnedDetail { get; private set; } = "";
    public string FailedText { get; private set; } = "";
    public string FailedDetail { get; private set; } = "";
    public string TopFactionText { get; private set; } = "";
    public string TopFactionDetail { get; private set; } = "";

    // ---- Work ------------------------------------------------------------------------------

    internal void Toggled(MissionRow row)
    {
        if (row.IsOpen) _open.Add(row.Mission.Id);
        else _open.Remove(row.Mission.Id);
        Save();
    }

    private void Save() => SavedState.Save(StateFile, new Saved(_sort, _filter, [.. _open]));

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsActiveTab));
        OnPropertyChanged(nameof(IsMassacreTab));
        OnPropertyChanged(nameof(IsHistoryTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Missions)] = tab.Key;
        _settings.Save();
    }

    private void Tick()
    {
        if (IsLoading) return;
        foreach (var r in Active) r.Refresh();
        Summarise(DateTimeOffset.Now);
        OnPropertyChanged(nameof(NextExpiryText));
        OnPropertyChanged(nameof(NextExpiryDetail));
        OnPropertyChanged(nameof(IsNextExpirySoon));
    }

    private void Rebuild()
    {
        var now = DateTimeOffset.Now;
        var t = _missions.Tracker;
        Active.Clear();
        Stacks.Clear();
        History.Clear();
        if (!IsLoading)
        {
            var all = t.Active.Values;
            var list = _sort switch
            {
                MissionSort.Reward => all.OrderByDescending(m => m.Reward),
                MissionSort.Destination => all.OrderBy(m => m.DestinationSystem ?? "￿", StringComparer.OrdinalIgnoreCase)
                    .ThenBy(m => m.DestinationStation ?? "", StringComparer.OrdinalIgnoreCase),
                MissionSort.Faction => all.OrderBy(m => m.Faction, StringComparer.OrdinalIgnoreCase),
                _ => all.OrderBy(m => m.IsDone ? 0 : 1).ThenBy(m => m.Expiry ?? DateTimeOffset.MaxValue),
            };
            foreach (var m in list.ThenBy(m => m.Accepted))
            {
                var row = new MissionRow(m, this);
                if (_open.Contains(m.Id)) row.SetOpen(true);
                Active.Add(row);
            }
            // Missions that are gone are forgotten as open.
            if (_open.RemoveWhere(id => !t.Active.ContainsKey(id)) > 0) Save();

            foreach (var s in t.MassacreStacks()) Stacks.Add(new MassacreStackRow(s));

            foreach (var r in t.History.Where(Keeps).Reverse()) History.Add(new MissionRecordRow(r));
        }
        Summarise(now);
        SummariseHistory();
        foreach (var f in Sorts) f.Refresh();
        OnPropertyChanged(string.Empty);
    }

    private void Summarise(DateTimeOffset now)
    {
        var active = IsLoading ? [] : _missions.Tracker.Active.Values.ToList();
        ActiveCountText = $"{active.Count} / {MissionTracker.MaxActive}";
        var wing = active.Count(m => m.Wing);
        var passengers = active.Sum(m => m.PassengerCount);
        var parts = new List<string>();
        if (wing > 0) parts.Add($"{wing} wing");
        if (passengers > 0) parts.Add($"{passengers} {(passengers == 1 ? "passenger" : "passengers")}");
        var massacre = active.Count(m => m.IsMassacre);
        if (massacre > 0) parts.Add($"{massacre} massacre");
        ActiveCountDetail = active.Count == 0 ? "No missions taken" : parts.Count > 0 ? string.Join(" · ", parts) : "Room for " + (MissionTracker.MaxActive - active.Count) + " more";
        RewardsText = Format.CreditsShort(active.Sum(m => m.Reward));
        RewardsDetail = active.Count == 0 ? "" : "Credits on completion, not counting materials";
        var ready = active.Where(m => m.IsDone).ToList();
        ReadyText = ready.Count.ToString(Inv);
        ReadyDetail = ready.Count == 0 ? "Nothing to hand in yet" : Format.CreditsShort(ready.Sum(m => m.Reward)) + " waiting";
        var next = active.Where(m => !m.IsDone && m.Expiry is { } e && e > now).MinBy(m => m.Expiry);
        if (next?.Expiry is { } exp)
        {
            NextExpiryText = MissionRow.Left(exp - now);
            NextExpiryDetail = next.Title;
            IsNextExpirySoon = exp - now < TimeSpan.FromHours(1);
        }
        else
        {
            NextExpiryText = "—";
            NextExpiryDetail = active.Count == 0 ? "" : "Nothing about to expire";
            IsNextExpirySoon = false;
        }
    }

    private void SummariseHistory()
    {
        var all = IsLoading ? [] : _missions.Tracker.History.ToList();
        var done = all.Where(r => r.Outcome == MissionOutcome.Completed).ToList();
        var failed = all.Count(r => r.Outcome == MissionOutcome.Failed);
        var abandoned = all.Count(r => r.Outcome == MissionOutcome.Abandoned);
        CompletedText = done.Count.ToString("#,0", Inv);
        CompletedDetail = all.Count == 0 ? "None yet" : $"{100.0 * done.Count / all.Count:0}% of {all.Count:#,0} missions";
        EarnedText = Format.CreditsShort(done.Sum(r => Math.Max(0, r.Reward)));
        var best = done.MaxBy(r => r.Reward);
        EarnedDetail = best is null ? "" : $"Best: {Format.CreditsShort(best.Reward)} · {best.Title}";
        FailedText = $"{failed:#,0} · {abandoned:#,0}";
        var fines = -all.Where(r => r.Outcome != MissionOutcome.Completed).Sum(r => Math.Min(0, r.Reward));
        FailedDetail = fines > 0 ? "Fines " + Format.CreditsShort(fines) : all.Count == 0 ? "" : "No fines";
        var top = done.Where(r => r.Faction.Length > 0).GroupBy(r => r.Faction, StringComparer.OrdinalIgnoreCase)
            .MaxBy(g => g.Count());
        TopFactionText = top?.Key ?? "—";
        TopFactionDetail = top is null ? "" : $"{top.Count():#,0} {(top.Count() == 1 ? "mission" : "missions")} · {Format.CreditsShort(top.Sum(r => r.Reward))}";
        Filters[0].Count = all.Count;
        Filters[1].Count = done.Count;
        Filters[2].Count = failed;
        Filters[3].Count = abandoned;
        foreach (var f in Filters) f.Refresh();
    }

    private bool Keeps(MissionRecord r) => _filter switch
    {
        MissionHistoryFilter.Completed => r.Outcome == MissionOutcome.Completed,
        MissionHistoryFilter.Failed => r.Outcome == MissionOutcome.Failed,
        MissionHistoryFilter.Abandoned => r.Outcome == MissionOutcome.Abandoned,
        _ => true,
    };
}

/// <summary>A mission you have; opens to show the rest of what the journal says about it.</summary>
public sealed class MissionRow : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly MissionsViewModel _owner;
    private bool _isOpen;

    public MissionRow(Mission mission, MissionsViewModel owner)
    {
        Mission = mission;
        _owner = owner;
        ToggleCommand = new RelayCommand(() =>
        {
            SetOpen(!_isOpen);
            _owner.Toggled(this);
        });
        Details = [.. MakeDetails(mission)];
    }

    public Mission Mission { get; }
    public RelayCommand ToggleCommand { get; }
    public IReadOnlyList<MissionDetail> Details { get; }

    public bool IsOpen => _isOpen;
    public string ChevronText => _isOpen ? "▾" : "▸";

    public string Title => Mission.Title;
    public bool IsWing => Mission.Wing;
    public bool IsReady => Mission.IsDone;
    public bool IsUnknown => Mission.DetailsUnknown;

    public string Faction => Mission.Faction;
    public bool HasFaction => Mission.Faction.Length > 0;

    public string DestinationSystem => Mission.DestinationSystem ?? "";
    public bool HasDestinationSystem => DestinationSystem.Length > 0;
    public string DestinationPlace => Mission.DestinationStation ?? Mission.DestinationSettlement ?? "";
    public bool HasDestinationPlace => DestinationPlace.Length > 0;
    public bool HasNoDestination => !HasDestinationSystem && !HasDestinationPlace;
    public string NoDestinationText => IsUnknown ? "Not in your journal files" : "";

    public string RewardText => Mission.Reward > 0 ? Format.CreditsShort(Mission.Reward) : "";

    public string ExpiresText
    {
        get
        {
            if (Mission.Expiry is not { } e) return "";
            var left = e - DateTimeOffset.Now;
            return left <= TimeSpan.Zero ? "Expired" : Left(left);
        }
    }

    public string ExpiresTip => Mission.Expiry is { } e ? "Expires " + e.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv) : "";
    public bool IsExpiringSoon => !IsReady && Mission.Expiry is { } e && e - DateTimeOffset.Now < TimeSpan.FromHours(1);
    public bool IsExpiringToday => !IsReady && !IsExpiringSoon && Mission.Expiry is { } e && e - DateTimeOffset.Now < TimeSpan.FromHours(6);

    public string ProgressText
    {
        get
        {
            var m = Mission;
            if (m.IsDone) return "";
            if (m.KillCount > 0) return $"{Math.Min(m.Kills, m.KillCount)} / {m.KillCount} kills";
            if (m.CargoTotal > 0 && (m.CargoDelivered > 0 || m.Wing)) return $"{m.CargoDelivered} / {m.CargoTotal} delivered";
            if (m.Commodity is { } c) return m.Count > 0 ? $"{m.Count} × {c}" : c;
            if (m.PassengerCount > 0) return $"{m.PassengerCount} {(m.PassengerCount == 1 ? "passenger" : "passengers")}";
            if (m.Target is { } t) return t;
            return "";
        }
    }

    /// <summary>How far it has come, 0 to 1, for kills and deliveries; null for the rest.</summary>
    public double Progress => Mission.KillCount > 0 ? Math.Min(1.0, (double)Mission.Kills / Mission.KillCount)
        : Mission.CargoTotal > 0 && (Mission.CargoDelivered > 0 || Mission.Wing) ? Math.Min(1.0, (double)Mission.CargoDelivered / Mission.CargoTotal)
        : 0;
    public bool HasProgress => !IsReady && (Mission.KillCount > 0 || (Mission.CargoTotal > 0 && (Mission.CargoDelivered > 0 || Mission.Wing)));

    internal void SetOpen(bool open)
    {
        if (_isOpen == open) return;
        _isOpen = open;
        OnPropertyChanged(nameof(IsOpen));
        OnPropertyChanged(nameof(ChevronText));
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(ExpiresText));
        OnPropertyChanged(nameof(IsExpiringSoon));
        OnPropertyChanged(nameof(IsExpiringToday));
    }

    /// <summary>"2d 4h", "3h 12m", "45m".</summary>
    public static string Left(TimeSpan t)
    {
        if (t <= TimeSpan.Zero) return "Expired";
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d {t.Hours}h";
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:00}m";
        return $"{Math.Max(1, (int)Math.Ceiling(t.TotalMinutes))}m";
    }

    private static IEnumerable<MissionDetail> MakeDetails(Mission m)
    {
        if (m.DetailsUnknown)
            yield return new("Note", "Taken before the journal files you have; the game only says its name and when it expires.", false);
        if (m.SourceStation is { } st || m.SourceSystem is not null)
            yield return new("Taken at", string.Join(" · ", new[] { m.SourceStation, m.SourceSystem }.Where(s => !string.IsNullOrEmpty(s))), true);
        if (!m.DetailsUnknown) yield return new("Accepted", m.Accepted.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv), false);
        if (m.Expiry is { } e) yield return new("Expires", e.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv), false);
        if (m.TargetFaction is { Length: > 0 } tf) yield return new("Target faction", tf, true);
        if (m.TargetType is { Length: > 0 } tt) yield return new("Target type", tt, false);
        if (m.Target is { Length: > 0 } tg) yield return new("Target", tg, true);
        if (m.Commodity is { Length: > 0 } c)
            yield return new("Cargo", m.Count > 0 ? $"{m.Count} × {c}" : c, false);
        if (m.CargoTotal > 0 && m.CargoDelivered > 0) yield return new("Delivered", $"{m.CargoDelivered} of {m.CargoTotal}", false);
        if (m.PassengerCount > 0)
        {
            var notes = new List<string> { $"{m.PassengerCount}" };
            if (m.PassengerType is { Length: > 0 } pt) notes.Add(MissionTracker.Humanize(pt.Replace("PassengerType_", "", StringComparison.OrdinalIgnoreCase)));
            if (m.PassengerVips) notes.Add("VIP");
            if (m.PassengerWanted) notes.Add("wanted");
            yield return new("Passengers", string.Join(" · ", notes), false);
        }
        if (m.Influence is { Length: > 0 } inf) yield return new("Influence", inf, false);
        if (m.Reputation is { Length: > 0 } rep) yield return new("Reputation", rep, false);
    }
}

/// <summary>One line of an open mission: "Taken at", "Jameson Memorial · Shinrarta Dezhra".</summary>
public sealed record MissionDetail(string Label, string Value, bool CanCopy)
{
    public bool IsPlain => !CanCopy;
}

/// <summary>A massacre stack: all missions against one target faction.</summary>
public sealed class MassacreStackRow(MassacreStack stack)
{
    public MassacreStack Stack { get; } = stack;
    public string TargetFaction => Stack.TargetFaction;
    public string TargetSystem => Stack.TargetSystem ?? "";
    public bool HasTargetSystem => TargetSystem.Length > 0;
    public string TargetTypeText => Stack.TargetType ?? "";
    public bool IsDone => Stack.IsDone;
    public string KillsText => $"{Stack.KillsRemaining} / {Stack.KillsTotal}";
    public string KillsDetail => Stack.IsDone ? "Done: hand them in" : $"{Stack.KillsDone} done";
    public string MissionsText => Stack.Missions.ToString(CultureInfo.InvariantCulture);
    public string MissionsDetail => $"from {Stack.Givers.Count} {(Stack.Givers.Count == 1 ? "faction" : "factions")}";
    public string RewardText => Format.CreditsShort(Stack.TotalReward);
    public string PerKillText => Stack.KillsTotal > 0 ? Format.CreditsShort(Stack.TotalReward / Stack.KillsTotal) + " per kill" : "";
    public double Progress => Stack.KillsTotal > 0 ? (double)Stack.KillsDone / Stack.KillsTotal : 0;
    public IReadOnlyList<StackGiverRow> Givers { get; } = [.. stack.Givers.Select(g => new StackGiverRow(g))];
}

public sealed class StackGiverRow(StackGiver giver)
{
    public string Faction { get; } = giver.Faction;
    public string MissionsText { get; } = $"{giver.Missions} {(giver.Missions == 1 ? "mission" : "missions")}";
    public string KillsText { get; } = $"{giver.KillsDone} / {giver.KillsNeeded} kills";
    public bool IsDone { get; } = giver.IsDone;
    public string RewardText { get; } = Format.CreditsShort(giver.Reward);
}

/// <summary>A mission that ended.</summary>
public sealed class MissionRecordRow(MissionRecord record)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public MissionRecord Record { get; } = record;
    public string WhenText { get; } = record.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public string Title => Record.Title;
    public string Faction => Record.Faction;
    public bool HasFaction => Record.Faction.Length > 0;
    public string WhereText { get; } = string.Join(" · ", new[] { record.Station, record.System }.Where(s => !string.IsNullOrEmpty(s)));
    public bool IsCompleted => Record.Outcome == MissionOutcome.Completed;
    public bool IsFailed => Record.Outcome == MissionOutcome.Failed;
    public bool IsAbandoned => Record.Outcome == MissionOutcome.Abandoned;
    public string RewardText { get; } = record.Reward switch
    {
        > 0 => Format.CreditsShort(record.Reward),
        < 0 => "− " + Format.CreditsShort(-record.Reward),
        _ => "",
    };
    public bool IsFine => Record.Reward < 0;

    /// <summary>Materials, commodities, permits and the faction effects, on the line under the title.</summary>
    public string ExtrasText { get; } = string.Join(" · ", record.Extras
        .Concat(record.Influence is { Length: > 0 } i ? ["Influence " + i] : [])
        .Concat(record.Reputation is { Length: > 0 } r ? ["Reputation " + r] : []));
    public bool HasExtras => ExtrasText.Length > 0;
}
