using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using EdVektor.App.Controls;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class TimingView : UserControl
{
    public TimingView() => InitializeComponent();

    /// <summary>Copies the session's report (load times, freezes, slow handlers) to paste into a message.</summary>
    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not TimingViewModel timing || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        var version = (TopLevel.GetTopLevel(this)?.DataContext as MainViewModel)?.VersionText ?? "";
        await clipboard.SetTextAsync(timing.Report(version));
        Copy.Flash(sender);
    }
}
