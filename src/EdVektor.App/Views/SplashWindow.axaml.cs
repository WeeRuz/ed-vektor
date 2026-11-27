using Avalonia;
using Avalonia.Controls;
using EdVektor.App.Services;
using Avalonia.Threading;

namespace EdVektor.App.Views;

/// <summary>The loading window: the app's name, what it is doing and a bar, until the main window is ready.</summary>
public partial class SplashWindow : Window
{
    private const double BarWidth = 374; // inside the padding and border

    public SplashWindow() => InitializeComponent();

    /// <summary>Opens in the middle of where the main window was last time (its monitor), not always on the main one.</summary>
    public void PlaceLikeMainWindow(SettingsStore settings)
    {
        if (settings.Current.Window is not { } saved) return;
        var screen = Screens.ScreenFromPoint(new PixelPoint(saved.X, saved.Y))
            ?? Screens.ScreenFromPoint(new PixelPoint(saved.X + 40, saved.Y + 40));
        if (screen is null) return; // that monitor is gone: centre on the main one
        var scaling = screen.Scaling;
        var area = screen.WorkingArea;
        // The window's size is saved in its own units; centre on it, kept inside the monitor.
        var cx = saved.X + (int)(saved.Width * scaling / 2);
        var cy = saved.Y + (int)(saved.Height * scaling / 2);
        var w = (int)(Width * scaling);
        var h = (int)(Height * scaling);
        var x = Math.Clamp(cx - w / 2, area.X, Math.Max(area.X, area.Right - w));
        var y = Math.Clamp(cy - h / 2, area.Y, Math.Max(area.Y, area.Bottom - h));
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(x, y);
    }

    /// <summary>Shows the next step (0 to 1 done), then waits until it has been drawn, so the work after it is seen to start.</summary>
    public Task StepAsync(string text, double done)
    {
        Step.Text = text.ToUpperInvariant();
        Bar.Width = BarWidth * Math.Clamp(done, 0, 1);
        var drawn = new TaskCompletionSource();
        RequestAnimationFrame(_ => Dispatcher.UIThread.Post(drawn.SetResult, DispatcherPriority.Background));
        return drawn.Task;
    }
}
