using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>
/// The home station on the trade pages: its name, "Where I am | Home station" (which the trades are worked out from)
/// and a way to clear it. The home is set on Market › Station.
/// </summary>
public sealed class HomeChoices : ObservableObject
{
    private readonly MarketService _market;

    private HomeChoices(MarketService market)
    {
        _market = market;
        Choices =
        [
            new("Where I am", () => !_market.UsesHome, () => _market.FromHome = false),
            new("Home station", () => _market.UsesHome, () => _market.FromHome = true),
        ];
        ClearCommand = new RelayCommand(() => _market.SetHome(null));
        market.HomeChanged += Refresh;
    }

    public static HomeChoices For(MarketService market) => new(market);

    public IReadOnlyList<SegmentChoice> Choices { get; }
    public RelayCommand ClearCommand { get; }

    public bool HasHome => _market.Home is not null;
    public bool HasNoHome => _market.Home is null;
    public string HomeName => _market.Home?.Station ?? "";
    public string HomeSystem => _market.Home?.System ?? "";

    /// <summary>The home's system position is not known, so the trades are worked out from where you are.</summary>
    public bool IsHomeUnplaced => _market.UsesHome && _market.Prices.PositionOf(_market.Home!.System) is null;

    private void Refresh()
    {
        foreach (var c in Choices) c.Refresh();
        foreach (var n in new[] { nameof(HasHome), nameof(HasNoHome), nameof(HomeName), nameof(HomeSystem), nameof(IsHomeUnplaced) })
            OnPropertyChanged(n);
    }
}
