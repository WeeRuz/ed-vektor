using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Services.AppMissions;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Accolades › Active Vektor Missions. Tab Active: what you took, how far along, how long is left, your points and daily
/// streak. Tab Completed: every mission done, failed or abandoned, and what you did most. The tab is saved.
/// </summary>
public sealed class ActiveMissionsViewModel : ObservableObject, IPageTabs
{
    public const string ActiveTab = "active", CompletedTab = "completed";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly AppMissionService _missions;
    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public ActiveMissionsViewModel(AppMissionService missions, Action openBoard, SettingsStore? settings = null)
    {
        _missions = missions;
        _settings = settings;
        Tabs =
        [
            new(ActiveTab, "Active", "The Vektor Missions you took: progress, time left, points and your daily streak.", Select),
            new(CompletedTab, "Completed", "Every Vektor Mission done, run out of time or abandoned, and what you did most.", Select),
        ];
        var tab = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.AppMissions));
        _tab = Tabs.FirstOrDefault(t => t.Key == tab) ?? Tabs[0];
        _tab.IsSelected = true;
        OpenBoardCommand = new RelayCommand(openBoard);
        missions.Changed += Rebuild;
        missions.Clock += Refresh;
        Rebuild();
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public bool IsActiveTab => _tab.Key == ActiveTab;
    public bool IsCompletedTab => _tab.Key == CompletedTab;

    public bool IsLoading => !_missions.IsReady;

    public ObservableCollection<MissionCardViewModel> Active { get; } = [];
    public bool HasActive => Active.Count > 0;
    public bool HasNoActive => Active.Count == 0;
    public string TakenText { get; private set; } = "";

    public string PointsText { get; private set; } = "";
    public string CompletedText { get; private set; } = "";
    public string CompletedDetail { get; private set; } = "";
    public string StreakText { get; private set; } = "";
    public string StreakDetail { get; private set; } = "";
    public string OfferedText { get; private set; } = "";

    public ObservableCollection<MissionHistoryRow> History { get; } = [];
    public bool HasHistory => History.Count > 0;
    public bool HasNoHistory => History.Count == 0;
    public string HistoryNote { get; private set; } = "";

    public ObservableCollection<MissionCategoryRow> Categories { get; } = [];
    public bool HasCategories => Categories.Count > 0;
    public string DifficultyText { get; private set; } = "";

    public RelayCommand OpenBoardCommand { get; }

    private void Rebuild()
    {
        using var _ = Perf.Activity("Active Vektor Missions rebuild");
        var s = _missions.Board.State;
        Active.Clear();
        foreach (var m in s.Active.OrderBy(m => m.Deadline ?? DateTimeOffset.MaxValue))
            Active.Add(new MissionCardViewModel(m, null, null, _missions.Abandon));
        TakenText = $"{s.Active.Count} of {MissionBoard.MaxActive}";

        PointsText = s.Points.ToString("#,0", Inv) + " points";
        CompletedText = s.Completed.ToString("#,0", Inv);
        CompletedDetail = $"{s.Failed:#,0} out of time · {s.History.Count(h => h.State == MissionState.Abandoned):#,0} abandoned";
        var offered = s.Offers.Count;
        OfferedText = offered == 1 ? "1 on the board" : $"{offered} on the board";

        History.Clear();
        foreach (var m in s.History) History.Add(new MissionHistoryRow(m));
        HistoryNote = s.Completed + s.Failed > s.History.Count ? $"The newest {s.History.Count:#,0}." : "";

        var done = s.History.Where(h => h.State == MissionState.Completed).ToList();
        Categories.Clear();
        var top = Math.Max(1, done.GroupBy(d => d.Category).Select(g => g.Count()).DefaultIfEmpty(0).Max());
        foreach (var g in done.GroupBy(d => d.Category).OrderByDescending(g => g.Count()))
            Categories.Add(new MissionCategoryRow(MissionText.Name(g.Key), g.Count(), (double)g.Count() / top, MissionLook.Brush(g.Key),
                MissionLook.Icon(g.Key)));
        DifficultyText = done.Count == 0 ? "" : string.Join(" · ", Enum.GetValues<MissionDifficulty>()
            .Select(d => $"{d} {done.Count(x => x.Difficulty == d)}"));

        Refresh();
        foreach (var name in new[]
        {
            nameof(IsLoading), nameof(HasActive), nameof(HasNoActive), nameof(TakenText), nameof(PointsText), nameof(CompletedText),
            nameof(CompletedDetail), nameof(OfferedText), nameof(HasHistory), nameof(HasNoHistory), nameof(HistoryNote),
            nameof(HasCategories), nameof(DifficultyText),
        }) OnPropertyChanged(name);
    }

    private void Refresh()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var c in Active) c.Refresh(now);
        var board = _missions.Board;
        var streak = board.StreakNow(now);
        StreakText = streak == 1 ? "1 day" : $"{streak} days";
        var doneToday = board.State.StreakDay == MissionBoard.DayKey(now);
        StreakDetail = doneToday
            ? $"a daily done today · best {board.State.BestStreak}"
            : $"do a daily today for +{MissionBoard.StreakBonus(streak + 1)} · best {board.State.BestStreak}";
        OnPropertyChanged(nameof(StreakText));
        OnPropertyChanged(nameof(StreakDetail));
    }

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsActiveTab));
        OnPropertyChanged(nameof(IsCompletedTab));
        if (_settings is { } s)
        {
            s.Current.SectionPages[nameof(SectionId.AppMissions)] = tab.Key;
            s.Save();
        }
    }
}
