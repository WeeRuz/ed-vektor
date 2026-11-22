using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class MarketView : UserControl
{
    public MarketView() => InitializeComponent();

    /// <summary>Clicking a market on the Market tabs copies its system's name, to paste in the galaxy map.</summary>
    private async void OnOfferPressed(object? sender, PointerPressedEventArgs e)
    {
        var system = (sender as Control)?.DataContext switch
        {
            OfferRow o => o.System,
            SaleStopRow s => s.System,
            TradeHopRow t => t.FromSystem,
            TradeLoopRow l => l.FromSystem,
            UnusualPriceRow u => u.System,
            AlertHitRow a => a.System,
            _ => null,
        };
        if (system is null) return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(system);
    }
}
