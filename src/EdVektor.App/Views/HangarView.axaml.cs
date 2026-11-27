using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using EdVektor.App.Controls;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class HangarView : UserControl
{
    public HangarView() => InitializeComponent();

    private ShipDetailViewModel? Ship => (DataContext as HangarViewModel)?.Selected;

    private async void OnCopyJson(object? sender, RoutedEventArgs e)
    {
        if (Ship?.LoadoutJson is not { } json || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(json);
        Copy.Flash(sender);
    }

    private void OnOpenEdsy(object? sender, RoutedEventArgs e) => Open(Ship?.EdsyUrl);

    private void OnOpenCoriolis(object? sender, RoutedEventArgs e) => Open(Ship?.CoriolisUrl);

    private async void Open(string? url)
    {
        if (url is null || TopLevel.GetTopLevel(this)?.Launcher is not { } launcher) return;
        await launcher.LaunchUriAsync(new Uri(url));
    }
}
