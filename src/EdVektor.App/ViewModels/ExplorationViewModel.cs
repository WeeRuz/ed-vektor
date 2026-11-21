using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>The Exploration page. Its tabs, built one at a time; the first is "Current system".</summary>
public sealed class ExplorationViewModel : ObservableObject, IPageTabs
{
    public const string CurrentTab = "current";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public ExplorationViewModel(CurrentSystemService system, JournalService journal, SettingsStore? settings = null,
        Action<int>? openBody = null, Action? openAccounts = null, SystemViewOption? view = null)
    {
        _settings = settings;
        Current = new CurrentSystemViewModel(system, journal, openBody, openAccounts, view);
        Tabs =
        [
            new(CurrentTab, "Current system", "The system you are in: its bodies, what they are worth and their signals.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Exploration));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    /// <summary>The Current system tab.</summary>
    public CurrentSystemViewModel Current { get; }

    public bool IsCurrentTab => _tab.Key == CurrentTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsCurrentTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Exploration)] = tab.Key;
        _settings.Save();
    }
}
