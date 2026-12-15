using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>Economy › Market and its tabs: Station, Cargo, Trade route planner, Trade suggestions, Find commodity, Deals &amp; alerts and Services; more tabs follow.</summary>
public sealed class MarketViewModel : ObservableObject, IPageTabs
{
    public const string StationTab = "station";
    public const string CargoTab = "cargo";
    public const string RoutesTab = "routes";
    public const string RunTab = "run";
    public const string SuggestionsTab = "suggestions";
    public const string FindTab = "find";
    public const string DealsTab = "deals";
    public const string ServicesTab = "services";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public MarketViewModel(MarketService market, SettingsStore? settings = null, Connections? connections = null, Action? openConnections = null,
        RouteService? routes = null, Action? showRoute = null)
    {
        _settings = settings;
        Station = new StationMarketViewModel(market);
        Cargo = new CargoViewModel(market, connections);
        Routes = new TradeRoutesViewModel(market, connections, routes, showRoute);
        Find = new FindCommodityViewModel(market, connections, openConnections);
        Deals = new DealsViewModel(market, connections);
        Services = new ServicesViewModel(market, connections, openConnections);
        Tabs =
        [
            new(StationTab, "Station", "The market you opened last: prices against the galactic average, what your hold sells for and the best deals.", Select),
            new(CargoTab, "Cargo", "Your hold and what you paid for it, where to sell it best, and every purchase and sale with its profit.", Select),
            new(RoutesTab, "Trade route planner", "Your own run from pinned orders and added trades, with follow-up deals at each stop, from where you are or your home station.", Select),
            new(SuggestionsTab, "Trade suggestions", "Trades around you or your home station: a route, round trips and the best single trades, close ones first.", Select),
            new(FindTab, "Find commodity", "Where to buy or sell a commodity near you, from the EDDN feed, Spansh and your own markets.", Select),
            new(DealsTab, "Deals & alerts", "Prices far off the galactic average, and alerts when a market meets your price.", Select),
            new(ServicesTab, "Services", "The nearest material traders, technology brokers, Interstellar Factors, Universal Cartographics, Vista Genomics and more.", Select),
        ];
        Routes.OpenPlanner = () => Select(Tabs.First(t => t.Key == RoutesTab));
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Market));
        // The Run planner became part of Trade routes (now the Trade route planner).
        if (saved == RunTab) saved = RoutesTab;
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public StationMarketViewModel Station { get; }
    public CargoViewModel Cargo { get; }
    public TradeRoutesViewModel Routes { get; }
    public RunPlannerViewModel Run => Routes.Run;
    public FindCommodityViewModel Find { get; }
    public DealsViewModel Deals { get; }
    public ServicesViewModel Services { get; }

    public bool IsStationTab => _tab.Key == StationTab;
    public bool IsCargoTab => _tab.Key == CargoTab;
    public bool IsRoutesTab => _tab.Key == RoutesTab;
    public bool IsSuggestionsTab => _tab.Key == SuggestionsTab;
    public bool IsFindTab => _tab.Key == FindTab;
    public bool IsDealsTab => _tab.Key == DealsTab;
    public bool IsServicesTab => _tab.Key == ServicesTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsStationTab));
        OnPropertyChanged(nameof(IsCargoTab));
        OnPropertyChanged(nameof(IsRoutesTab));
        OnPropertyChanged(nameof(IsSuggestionsTab));
        OnPropertyChanged(nameof(IsFindTab));
        OnPropertyChanged(nameof(IsDealsTab));
        OnPropertyChanged(nameof(IsServicesTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Market)] = tab.Key;
        _settings.Save();
    }
}
