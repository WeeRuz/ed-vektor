using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class MarketView : UserControl
{
    public MarketView() => InitializeComponent();

    /// <summary>Clicking a market on Find commodity copies its system's name, to paste in the galaxy map.</summary>
    private async void OnOfferPressed(object? sender, PointerPressedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not OfferRow row) return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(row.System);
    }
}
