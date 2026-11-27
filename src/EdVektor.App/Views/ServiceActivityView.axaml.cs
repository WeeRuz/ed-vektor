using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using EdVektor.App.Services;

namespace EdVektor.App.Views;

public partial class ServiceActivityView : UserControl
{
    public ServiceActivityView() => InitializeComponent();

    private async void OnCopyExchange(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ApiChannel channel && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        { await clipboard.SetTextAsync(channel.ExchangeText); Controls.Copy.Flash(sender); }
    }
}
