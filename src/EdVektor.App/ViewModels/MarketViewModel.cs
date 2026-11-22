using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>Economy › Market and its tabs: Station, Cargo and Find commodity; more tabs follow.</summary>
public sealed class MarketViewModel : ObservableObject, IPageTabs
{
    public const string StationTab = "station";
    public const string CargoTab = "cargo";
    public const string FindTab = "find";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public MarketViewModel(MarketService market, SettingsStore? settings = null, Connections? connections = null, Action? openConnections = null)
    {
        _settings = settings;
        Station = new StationMarketViewModel(market);
        Cargo = new CargoViewModel(market, connections);
        Find = new FindCommodityViewModel(market, connections, openConnections);
        Tabs =
        [
            new(StationTab, "Station", "The market you opened last: prices against the galactic average, what your hold sells for and the best deals.", Select),
            new(CargoTab, "Cargo", "Your hold and what you paid for it, where to sell it best, and every purchase and sale with its profit.", Select),
            new(FindTab, "Find commodity", "Where to buy or sell a commodity near you, from the EDDN feed, Spansh and your own markets.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Market));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public StationMarketViewModel Station { get; }
    public CargoViewModel Cargo { get; }
    public FindCommodityViewModel Find { get; }

    public bool IsStationTab => _tab.Key == StationTab;
    public bool IsCargoTab => _tab.Key == CargoTab;
    public bool IsFindTab => _tab.Key == FindTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsStationTab));
        OnPropertyChanged(nameof(IsCargoTab));
        OnPropertyChanged(nameof(IsFindTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Market)] = tab.Key;
        _settings.Save();
    }
}
