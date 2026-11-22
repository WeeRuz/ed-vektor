using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>The pin on a list row: pins the order for Market › Run planner, or takes the pin away.</summary>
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
            _market?.TogglePin(_pin with { Pinned = DateTimeOffset.UtcNow });
            Refresh();
        });
    }

    public RelayCommand ToggleCommand { get; }
    public bool CanPin => _market is not null;
    public bool IsPinned => _market?.IsPinned(_pin.MarketId, _pin.Symbol, _pin.SellHere) == true;
    public string Tip => IsPinned
        ? "Pinned for the Run planner. Click to take the pin away"
        : $"Pin for the Run planner: {(_pin.SellHere ? "sell" : "buy")} {EdVektor.Journal.CommodityCatalog.NameOf(_pin.Symbol)} at {_pin.Station}";

    public void Refresh()
    {
        OnPropertyChanged(nameof(IsPinned));
        OnPropertyChanged(nameof(Tip));
    }
}
