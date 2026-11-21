using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class ExobiologyView : UserControl
{
    public ExobiologyView() => InitializeComponent();

    /// <summary>Clicking a codex row copies the system name (to paste into the galaxy map).</summary>
    private async void OnCodexRowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: CodexRow row } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(row.System);
    }
}
