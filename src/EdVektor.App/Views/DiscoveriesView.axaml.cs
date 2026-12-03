using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class DiscoveriesView : UserControl
{
    public DiscoveriesView() => InitializeComponent();

    /// <summary>Clicking an unsold system opens or closes it; a right-click copies its name.</summary>
    private async void OnSystemPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: UnsoldSystemRow row } control) return;
        if (e.GetCurrentPoint(control).Properties.IsRightButtonPressed)
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) { await clipboard.SetTextAsync(row.Name); Controls.Copy.Flash(sender); }
            return;
        }
        row.ToggleCommand.Execute(null);
    }

    /// <summary>A sale or a death opens or closes.</summary>
    private void OnTogglePressed(object? sender, PointerPressedEventArgs e)
    {
        var command = (sender as Control)?.DataContext switch
        {
            SaleRow s => s.ToggleCommand,
            DeathRow d => d.ToggleCommand,
            _ => null,
        };
        command?.Execute(null);
    }

    /// <summary>Clicking a first copies its system's name.</summary>
    private async void OnFirstPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: FirstRow row } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            { await clipboard.SetTextAsync(row.SystemName); Controls.Copy.Flash(sender); }
    }

    /// <summary>Clicking a codex row copies the system name (to paste into the galaxy map).</summary>
    private async void OnCodexRowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: CodexRow row } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            { await clipboard.SetTextAsync(row.System); Controls.Copy.Flash(sender); }
    }

    /// <summary>Clicking a lit codex chip copies the system it was last logged in.</summary>
    private async void OnCodexChipPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: CodexChip { LastSystem: { } system } } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            { await clipboard.SetTextAsync(system); Controls.Copy.Flash(sender); }
    }
}
