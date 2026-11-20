using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class NavigationView : UserControl
{
    public NavigationView() => InitializeComponent();

    /// <summary>A click on a row copies the system's name, to paste into the galaxy map.</summary>
    private async void CopyName(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: RouteStopRow row } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(row.Name);
            (DataContext as NavigationViewModel)?.ShowCopied(row.Name);
        }
    }
}
