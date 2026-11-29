using Avalonia;

namespace EdVektor.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Started by the old version after an update: let it close first.
        Services.UpdateService.WaitForOldApp(args);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the XAML previewer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
