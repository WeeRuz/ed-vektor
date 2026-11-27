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
            { await clipboard.SetTextAsync(row.Name); Controls.Copy.Flash(sender); }
            (DataContext as NavigationViewModel)?.ShowCopied(row.Name);
        }
    }

    /// <summary>Same for a row of a plotted route.</summary>
    private async void CopyPlottedName(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: PlottedJumpRow row } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            { await clipboard.SetTextAsync(row.Name); Controls.Copy.Flash(sender); }
    }

    /// <summary>Same for a neutron waypoint.</summary>
    private async void CopyWaypointName(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: NeutronStopRow row } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            { await clipboard.SetTextAsync(row.Name); Controls.Copy.Flash(sender); }
    }

    /// <summary>Enter in the via box adds the system.</summary>
    private void ViaKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key != Avalonia.Input.Key.Enter || sender is not Control { DataContext: NeutronRouterViewModel vm }) return;
        vm.AddViaCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>Same for a carrier jump.</summary>
    private async void CopyCarrierName(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: CarrierJumpRow row } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            { await clipboard.SetTextAsync(row.Name); Controls.Copy.Flash(sender); }
    }

    private async void CopyColonisationName(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ColonisationHopRow row } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            { await clipboard.SetTextAsync(row.Name); Controls.Copy.Flash(sender); }
    }

    /// <summary>Enter in the carrier's stop box adds the system.</summary>
    private void CarrierViaKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key != Avalonia.Input.Key.Enter || sender is not Control { DataContext: CarrierPlotterViewModel vm }) return;
        vm.AddViaCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>A Road to Riches row copies the system's name, or the body's full name.</summary>
    private async void CopyRichesName(object? sender, RoutedEventArgs e)
    {
        var name = (sender as Control)?.DataContext switch
        {
            RichesSystemRow s => s.Name,
            RichesBodyRow b => b.FullName,
            _ => null,
        };
        if (name is not null && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) { await clipboard.SetTextAsync(name); Controls.Copy.Flash(sender); }
    }

    /// <summary>Opens the button's Tag (a web address) in the browser.</summary>
    private async void OnLink(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string url } || TopLevel.GetTopLevel(this)?.Launcher is not { } launcher) return;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            await launcher.LaunchUriAsync(uri);
    }
}
