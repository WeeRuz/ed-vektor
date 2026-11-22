using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>Economy › Market and its tabs. Station is built; more tabs (cargo and trades, trade routes, find commodity) follow.</summary>
public sealed class MarketViewModel : ObservableObject, IPageTabs
{
    public const string StationTab = "station";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public MarketViewModel(MarketService market, SettingsStore? settings = null)
    {
        _settings = settings;
        Station = new StationMarketViewModel(market);
        Tabs =
        [
            new(StationTab, "Station", "The market you opened last: prices against the galactic average, what your hold sells for and the best deals.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Market));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public StationMarketViewModel Station { get; }

    public bool IsStationTab => _tab.Key == StationTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsStationTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Market)] = tab.Key;
        _settings.Save();
    }
}
