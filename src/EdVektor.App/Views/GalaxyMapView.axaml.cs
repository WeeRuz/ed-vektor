using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class GalaxyMapView : UserControl
{
    public GalaxyMapView()
    {
        InitializeComponent();
        Map.Picked += target => (DataContext as GalaxyMapViewModel)?.Select(target);
    }

    private void OnHit(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: MapSearchHit hit }) (DataContext as GalaxyMapViewModel)?.Choose(hit);
    }

    /// <summary>Copies the button's Tag.</summary>
    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string { Length: > 0 } text } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }
}
