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

    public AccoladesOverviewViewModel(AccoladeService accolades)
    {
        _accolades = accolades;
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
    public string NewText { get; private set; } = "";
    public bool HasNew { get; private set; }

    /// <summary>Accolades earned, newest first.</summary>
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

        var level = r.Level;
        var start = AccoladePoints.LevelStart(level);
        var next = AccoladePoints.LevelStart(level + 1);
        LevelText = level.ToString(Inv);
        ScoreText = r.Score.ToString("#,0", Inv) + " points";
        NextLevelText = $"{(next - r.Score):#,0} points to level {level + 1}";
        LevelProgress = next > start ? (double)(r.Score - start) / (next - start) : 0;

        EarnedText = r.Earned.ToString("#,0", Inv);
        EarnedDetail = "accolades from your whole journal";
        FindsText = $"{r.Found.Count} of {RecordKinds.Finds.Count}";
        FindsDetail = r.Found.Count == RecordKinds.Finds.Count ? "every rare find made" : $"{RecordKinds.Finds.Count - r.Found.Count} still to find";
        var tiers = r.Reached.Values.Sum(v => v.Tier);
        TiersText = $"{tiers} of {Milestones.TierTotal}";
        TiersDetail = $"{r.Reached.Values.Count(v => v.Tier == Milestones.TierCount)} milestones at tier V";
        RecordsText = r.Best.Count.ToString("#,0", Inv);
        RecordsDetail = $"held · {r.RecordsBeaten:#,0} beaten so far";

        Timeline.Clear();
        var newCount = 0;
        foreach (var a in r.Timeline.Reverse())
        {
            var isNew = seen is { } s && a.Time > s;
            if (isNew) newCount++;
            Timeline.Add(new AccoladeRow(a, isNew));
        }
        HasNew = newCount > 0;
        NewText = newCount == 1 ? "1 new" : $"{newCount} new";
        TimelineNote = r.Earned > r.TimelineCount
            ? $"The newest {r.TimelineCount:#,0} of {r.Earned:#,0}." : "";

        var rows = Milestones.All.Select(m => new MilestoneRow(m, r)).ToList();
        NextUp.Clear();
        foreach (var m in rows.Where(m => !m.IsComplete).OrderByDescending(m => m.Progress).Take(6)) NextUp.Add(m);

        foreach (var name in new[]
        {
            nameof(IsLoading), nameof(LevelText), nameof(ScoreText), nameof(NextLevelText), nameof(LevelProgress), nameof(EarnedText),
            nameof(EarnedDetail), nameof(FindsText), nameof(FindsDetail), nameof(TiersText), nameof(TiersDetail), nameof(RecordsText),
            nameof(RecordsDetail), nameof(NewText), nameof(HasNew), nameof(HasTimeline), nameof(HasNoTimeline), nameof(TimelineNote),
            nameof(HasNextUp),
        }) OnPropertyChanged(name);
    }
}
