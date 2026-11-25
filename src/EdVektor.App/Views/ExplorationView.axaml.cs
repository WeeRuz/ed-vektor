using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class ExplorationView : UserControl
{
    public ExplorationView() => InitializeComponent();

    /// <summary>Opens the button's Tag (a web address) in the browser.</summary>
    private async void OnLink(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string url } || TopLevel.GetTopLevel(this)?.Launcher is not { } launcher) return;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            await launcher.LaunchUriAsync(uri);
    }

    /// <summary>Clicking a history row copies the system name (to paste into the galaxy map).</summary>
    private async void OnHistoryRowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: HistoryRow row } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            { await clipboard.SetTextAsync(row.Name); Controls.Copy.Flash(sender); }
    }
}
