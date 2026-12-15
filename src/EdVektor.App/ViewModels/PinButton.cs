using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>"+ Planner" on a list row: adds the order to Market › Trade route planner, or takes it out again.</summary>
public sealed class PinButton : ObservableObject
{
    private readonly MarketService? _market;
    private readonly MarketPin _pin;

    public PinButton(MarketService? market, MarketPin pin)
    {
        _market = market;
        _pin = pin;
        ToggleCommand = new RelayCommand(() =>
        {
            if (_market?.TogglePin(_pin with { Pinned = DateTimeOffset.UtcNow }) == true) EdVektor.App.Services.AppToast.Show("Added to trade route planner");
            Refresh();
        });
    }

    public RelayCommand ToggleCommand { get; }
    public bool CanPin => _market is not null;
    public bool IsPinned => _market?.IsPinned(_pin.MarketId, _pin.Symbol, _pin.SellHere) == true;
    public string Label => IsPinned ? "✓ Planner" : "+ Planner";
    public string Tip => IsPinned
        ? "In the trade route planner. Click to take it out"
        : $"Add to planner: {(_pin.SellHere ? "sell" : "buy")} {EdVektor.Journal.CommodityCatalog.NameOf(_pin.Symbol)} at {_pin.Station}";

    public void Refresh()
    {
        OnPropertyChanged(nameof(IsPinned));
        OnPropertyChanged(nameof(Tip));
        OnPropertyChanged(nameof(Label));
    }
}
