using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class ExobiologyView : UserControl
{
    public ExobiologyView() => InitializeComponent();

    /// <summary>A Find planets row copies the system's name (or the body's on Spansh's route).</summary>
    private async void OnFindRowPressed(object? sender, PointerPressedEventArgs e)
    {
        var name = (sender as Control)?.DataContext switch
        {
            FindPlanetRow p => p.System,
            SureSystemRow s => s.Name,
            SureBodyRow b => b.FullName,
            _ => null,
        };
        if (name is not null && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) { await clipboard.SetTextAsync(name); Controls.Copy.Flash(sender); }
    }

    /// <summary>Opens the button's Tag (a web address) in the browser.</summary>
    private async void OnLink(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string url } || TopLevel.GetTopLevel(this)?.Launcher is not { } launcher) return;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            await launcher.LaunchUriAsync(uri);
    }

    /// <summary>A Find planets row copies the system's name (or the body's on Spansh's route).</summary>
    private async void OnFindRowPressed(object? sender, PointerPressedEventArgs e)
    {
        var name = (sender as Control)?.DataContext switch
        {
            FindPlanetRow p => p.System,
            SureSystemRow s => s.Name,
            SureBodyRow b => b.FullName,
            _ => null,
        };
        if (name is not null && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(name);
    }

    /// <summary>Opens the button's Tag (a web address) in the browser.</summary>
    private async void OnLink(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string url } || TopLevel.GetTopLevel(this)?.Launcher is not { } launcher) return;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            await launcher.LaunchUriAsync(uri);
    }
}
