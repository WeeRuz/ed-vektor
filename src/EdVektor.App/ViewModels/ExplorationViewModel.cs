using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>The Exploration page and its tabs: Current system, To-do and History.</summary>
public sealed class ExplorationViewModel : ObservableObject, IPageTabs
{
    public const string CurrentTab = "current";
    public const string TodoTab = "todo";
    public const string HistoryTab = "history";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public ExplorationViewModel(CurrentSystemService system, JournalService journal, SettingsStore? settings = null,
        Action<int>? openBody = null, Action? openAccounts = null, SystemViewOption? view = null,
        ExplorationHistoryService? history = null, TodoOption? todo = null)
    {
        _settings = settings;
        Current = new CurrentSystemViewModel(system, journal, openBody, openAccounts, view);
        Todo = new TodoViewModel(system, ShowBody, openBody, rules: todo);
        History = history is null ? null : new HistoryViewModel(history, view);
        Tabs =
        [
            new(CurrentTab, "Current system", "The system you are in: its bodies, what they are worth and their signals.", Select),
            new(TodoTab, "To-do", "What is left to do in the system you are in: bodies to find, map and sample.", Select),
            .. history is null ? Array.Empty<PageTabViewModel>()
                : [new(HistoryTab, "History", "Every system you have scanned, and whether its data is sold, unsold or lost.", Select)],
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Exploration));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    /// <summary>The Current system tab.</summary>
    public CurrentSystemViewModel Current { get; }

    public bool IsCurrentTab => _tab.Key == CurrentTab;
    public bool IsTodoTab => _tab.Key == TodoTab;
    public bool IsHistoryTab => _tab.Key == HistoryTab;

    /// <summary>The To-do tab.</summary>
    public TodoViewModel Todo { get; }

    /// <summary>The History tab; null without the history service (tests).</summary>
    public HistoryViewModel? History { get; }

    /// <summary>Picks a body under Current system and goes there (from the to-do list).</summary>
    private void ShowBody(int bodyId)
    {
        if (Current.Rows.FirstOrDefault(r => r.Body.BodyId == bodyId) is { } row) Current.Select(row);
        Select(Tabs[0]);
    }

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsCurrentTab));
        OnPropertyChanged(nameof(IsTodoTab));
        OnPropertyChanged(nameof(IsHistoryTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Exploration)] = tab.Key;
        _settings.Save();
    }
}
