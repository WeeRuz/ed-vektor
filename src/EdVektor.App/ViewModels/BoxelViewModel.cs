using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>The Boxel page and its tabs: Boxel (fly through one) and Boxel finder (which are near you).</summary>
public sealed class BoxelViewModel : ObservableObject, IPageTabs
{
    public const string ExpeditionTab = "boxel";
    public const string FinderTab = "finder";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public BoxelViewModel(Connections connections, CurrentSystemService system, RouteService routes, BoxelService proofs,
        ExplorationHistoryService history, Action showRoute, Action openAccounts, SettingsStore? settings = null)
    {
        _settings = settings;
        Expedition = new BoxelExpeditionViewModel(connections, system, routes, proofs, history, showRoute, openAccounts);
        Tabs =
        [
            new(ExpeditionTab, "Boxel", "A boxel's systems by number, a batch at a time, and how to find its end.", Select),
            new(FinderTab, "Boxel finder", "Boxels with systems logged near you, how big they are and how much you have visited.", Select),
        ];
        Finder = new BoxelFinderViewModel(connections, system, history, name =>
        {
            Select(Tabs[0]);
            Expedition.OpenFromFinder(name);
        }, openAccounts, Expedition.SizeOf);
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Boxel));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public BoxelExpeditionViewModel Expedition { get; }
    public BoxelFinderViewModel Finder { get; }

    public bool IsExpeditionTab => _tab.Key == ExpeditionTab;
    public bool IsFinderTab => _tab.Key == FinderTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsExpeditionTab));
        OnPropertyChanged(nameof(IsFinderTab));
        if (IsFinderTab) Finder.Refresh();
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Boxel)] = tab.Key;
        _settings.Save();
    }
}
