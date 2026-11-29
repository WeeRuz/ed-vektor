using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Services.Accolades;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Accolades › Overview: the whole of Accolades at a glance. Your level and score, how many accolades, rare finds,
/// milestone tiers and records you have, everything earned (newest first, new ones marked) and the milestones closest
/// to their next tier. Its own page (WeeRuz 2026-11-27): later Accolades pages add to it.
/// </summary>
public sealed class AccoladesOverviewViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly AccoladeService _accolades;
    private readonly AppMissionService? _missions;

    public AccoladesOverviewViewModel(AccoladeService accolades, AppMissionService? missions = null)
    {
        _accolades = accolades;
        _missions = missions;
        MarkSeenCommand = new RelayCommand(() => _accolades.MarkSeen());
        accolades.Changed += Rebuild;
        Rebuild();
    }

    public bool IsLoading => !_accolades.IsReady;

    public string LevelText { get; private set; } = "";
    public string ScoreText { get; private set; } = "";
    public string NextLevelText { get; private set; } = "";
    public double LevelProgress { get; private set; }
    public string EarnedText { get; private set; } = "";
    public string EarnedDetail { get; private set; } = "";
    public string FindsText { get; private set; } = "";
    public string FindsDetail { get; private set; } = "";
    public string TiersText { get; private set; } = "";
    public string TiersDetail { get; private set; } = "";
    public string RecordsText { get; private set; } = "";
    public string RecordsDetail { get; private set; } = "";
    public string MissionsText { get; private set; } = "";
    public string MissionsDetail { get; private set; } = "";
    public bool HasMissions => _missions is not null;
    public string NewText { get; private set; } = "";
    public bool HasNew { get; private set; }

    /// <summary>Accolades earned, newest first.</summary>
    /// <summary>How many of the latest accolades the Recently earned card lists.</summary>
    private const int TimelineShown = 100;

    public ObservableCollection<AccoladeRow> Timeline { get; } = [];
    public bool HasTimeline => !IsLoading && Timeline.Count > 0;
    public bool HasNoTimeline => !IsLoading && Timeline.Count == 0;
    public string TimelineNote { get; private set; } = "";

    /// <summary>The milestones nearest their next tier.</summary>
    public ObservableCollection<MilestoneRow> NextUp { get; } = [];
    public bool HasNextUp => NextUp.Count > 0;

    public RelayCommand MarkSeenCommand { get; }


    private void Rebuild()
    {
        using var _ = Perf.Activity("Accolades overview rebuild");
        var r = _accolades.Records;
        var seen = _accolades.SeenUntil;

        var score = _accolades.Score;
        var level = _accolades.Level;
        var start = AccoladePoints.LevelStart(level);
        var next = AccoladePoints.LevelStart(level + 1);
        LevelText = level.ToString(Inv);
        ScoreText = score.ToString("#,0", Inv) + " points";
        NextLevelText = $"{(next - score):#,0} points to level {level + 1}";
        LevelProgress = next > start ? (double)(score - start) / (next - start) : 0;

        EarnedText = _accolades.EarnedCount.ToString("#,0", Inv);
        EarnedDetail = "accolades from your whole journal";
        FindsText = $"{r.Found.Count} of {RecordKinds.Finds.Count}";
        FindsDetail = r.Found.Count == RecordKinds.Finds.Count ? "every rare find made" : $"{RecordKinds.Finds.Count - r.Found.Count} still to find";
        var tiers = r.Reached.Values.Sum(v => v.Tier);
        TiersText = $"{tiers} of {Milestones.TierTotal}";
        TiersDetail = $"{r.Reached.Values.Count(v => v.Tier == Milestones.TierCount)} milestones at tier V";
        RecordsText = r.Best.Count.ToString("#,0", Inv);
        RecordsDetail = $"held · {r.RecordsBeaten:#,0} beaten so far";
        if (_missions is { } missions)
        {
            var st = missions.Board.State;
            MissionsText = st.Completed.ToString("#,0", Inv);
            MissionsDetail = $"done · {st.Points:#,0} points · {st.Active.Count} active";
        }

        Timeline.Clear();
        var newCount = 0;
        var timeline = _accolades.Timeline;
        foreach (var a in timeline.Reverse())
        {
            var isNew = seen is { } s && a.Time > s;
            if (isNew) newCount++;
            if (Timeline.Count < TimelineShown) Timeline.Add(new AccoladeRow(a, isNew));
        }
        HasNew = newCount > 0;
        NewText = newCount == 1 ? "1 new" : $"{newCount} new";
        TimelineNote = _accolades.EarnedCount > Timeline.Count
            ? $"The newest {Timeline.Count:#,0} of {_accolades.EarnedCount:#,0}." : "";

        var rows = Milestones.All.Select(m => new MilestoneRow(m, r)).ToList();
        NextUp.Clear();
        foreach (var m in rows.Where(m => !m.IsComplete).OrderByDescending(m => m.Progress).Take(6)) NextUp.Add(m);

        foreach (var name in new[]
        {
            nameof(IsLoading), nameof(LevelText), nameof(ScoreText), nameof(NextLevelText), nameof(LevelProgress), nameof(EarnedText),
            nameof(EarnedDetail), nameof(FindsText), nameof(FindsDetail), nameof(TiersText), nameof(TiersDetail), nameof(RecordsText),
            nameof(RecordsDetail), nameof(MissionsText), nameof(MissionsDetail), nameof(NewText), nameof(HasNew), nameof(HasTimeline), nameof(HasNoTimeline), nameof(TimelineNote),
            nameof(HasNextUp),
        }) OnPropertyChanged(name);
    }
}
