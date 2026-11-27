using Avalonia.Controls;
using Avalonia.Threading;

namespace EdVektor.App.Views;

/// <summary>The loading window: the app's name, what it is doing and a bar, until the main window is ready.</summary>
public partial class SplashWindow : Window
{
    private const double BarWidth = 374; // inside the padding and border

    public SplashWindow() => InitializeComponent();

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
