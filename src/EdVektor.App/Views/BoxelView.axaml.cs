using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class BoxelView : UserControl
{
    public BoxelView() => InitializeComponent();

    /// <summary>A row copies the system's (or boxel's) name, to paste into the galaxy map.</summary>
    private async void OnRowPressed(object? sender, PointerPressedEventArgs e)
    {
        var name = (sender as Control)?.DataContext switch
        {
            BoxelSystemRow r => r.Name,
            FinderBoxelRow f => f.Name,
            _ => null,
        };
        if (name is not null && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) { await clipboard.SetTextAsync(name); Controls.Copy.Flash(sender); }
    }

    /// <summary>Copies the button's Tag.</summary>
    private async void OnCopy(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Control { Tag: string { Length: > 0 } text } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            { await clipboard.SetTextAsync(text); Controls.Copy.Flash(sender); }
    }
}
