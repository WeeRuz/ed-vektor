using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>Economy › Market and its tabs: Station, Cargo, Trade routes, Find commodity and Deals &amp; alerts; more tabs follow.</summary>
public sealed class MarketViewModel : ObservableObject, IPageTabs
{
    public const string StationTab = "station";
    public const string CargoTab = "cargo";
    public const string RoutesTab = "routes";
    public const string FindTab = "find";
    public const string DealsTab = "deals";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public MarketViewModel(MarketService market, SettingsStore? settings = null, Connections? connections = null, Action? openConnections = null)
    {
        _settings = settings;
        Station = new StationMarketViewModel(market);
        Cargo = new CargoViewModel(market, connections);
        Routes = new TradeRoutesViewModel(market, connections);
        Find = new FindCommodityViewModel(market, connections, openConnections);
        Deals = new DealsViewModel(market, connections);
        Tabs =
        [
            new(StationTab, "Station", "The market you opened last: prices against the galactic average, what your hold sells for and the best deals.", Select),
            new(CargoTab, "Cargo", "Your hold and what you paid for it, where to sell it best, and every purchase and sale with its profit.", Select),
            new(RoutesTab, "Trade routes", "Where to buy a load and where to sell it around you: the best trades, round trips and a route from here.", Select),
            new(FindTab, "Find commodity", "Where to buy or sell a commodity near you, from the EDDN feed, Spansh and your own markets.", Select),
            new(DealsTab, "Deals & alerts", "Prices far off the galactic average, and alerts when a market meets your price.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Market));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public StationMarketViewModel Station { get; }
    public CargoViewModel Cargo { get; }
    public TradeRoutesViewModel Routes { get; }
    public FindCommodityViewModel Find { get; }
    public DealsViewModel Deals { get; }

    public bool IsStationTab => _tab.Key == StationTab;
    public bool IsCargoTab => _tab.Key == CargoTab;
    public bool IsRoutesTab => _tab.Key == RoutesTab;
    public bool IsFindTab => _tab.Key == FindTab;
    public bool IsDealsTab => _tab.Key == DealsTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsStationTab));
        OnPropertyChanged(nameof(IsCargoTab));
        OnPropertyChanged(nameof(IsRoutesTab));
        OnPropertyChanged(nameof(IsFindTab));
        OnPropertyChanged(nameof(IsDealsTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Market)] = tab.Key;
        _settings.Save();
    }
}
