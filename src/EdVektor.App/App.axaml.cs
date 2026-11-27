using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.App.Views;

namespace EdVektor.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Load times, slow handlers and freezes (status bar, perf-log.txt), from the very start.
            PerfLog.Instance = new PerfLog(Path.Combine(SavedState.Folder, "perf-log.txt"));
            var stallWatch = new StallWatch();

            // A small loading window shows at once; the services, pages and main window are made after it is drawn.
            // Until the main window is up, closing the app is done by hand (the loading window is not the app).
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;
            var splash = new SplashWindow();
            desktop.MainWindow = splash;
            splash.Opened += async (_, _) =>
            {
                Perf.LogSinceStart("App start › loading window");
                await StartAsync(desktop, splash, stallWatch);
            };

            // Ctrl+C in the terminal (dotnet run): shut down cleanly on the UI thread.
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                Dispatcher.UIThread.Post(() => desktop.Shutdown());
            };

            // Git Bash (mintty) does not always pass Ctrl+C on to native programs; it may just kill
            // `dotnet run` and leave this process behind. So when started by `dotnet`, exit with it.
            if (OperatingSystem.IsWindows())
                ExitWithLauncher(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The start, step by step behind the loading window; each step is drawn on it before it runs.</summary>
    private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, SplashWindow splash, StallWatch stallWatch)
    {
        await splash.StepAsync("Reading settings", 0.05);
        var settings = new SettingsStore();

        await splash.StepAsync("Opening the journal", 0.15);
        var journal = new JournalService();
        using (Perf.Activity("Start: journal reader")) journal.Start(settings.Current.JournalFolder ?? EdVektor.Journal.JournalLocator.DefaultFolder());

        await splash.StepAsync("Connecting services", 0.25);
        var api = new ApiActivity();
        if (Environment.GetEnvironmentVariable("EDVEKTOR_DEMO_API") is { Length: > 0 }) api.StartDemo();
        Connections connections;
        using (Perf.Activity("Start: connections")) connections = new Connections(settings, journal, api);

        await splash.StepAsync("Preparing pages", 0.4);
        MainViewModel main;
        using (Perf.Activity("Start: services and pages")) main = new MainViewModel(settings, journal, api, connections);

        await splash.StepAsync("Building the window", 0.7);
        MainWindow window;
        using (Perf.Activity("Start: main window")) window = new MainWindow { DataContext = main };
        WindowPlacementKeeper.Attach(window, settings);
        Perf.TopLevelForFrames = window;

        await splash.StepAsync("Drawing", 0.9);
        window.Opened += (_, _) =>
        {
            Perf.FinishStartup(main.PageName());
            splash.Close();
        };
        // Closing the main window ends the app: the overlay windows must not keep it running.
        desktop.MainWindow = window;
        desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
        // The overlays open a moment after the window, so the first page is not kept waiting.
        window.Opened += (_, _) => DispatcherTimer.RunOnce(
            () =>
            {
                using (Perf.Activity("Start: overlays")) main.Overlays.Start(window);
            }, TimeSpan.FromSeconds(1.5));
        // The galaxy map's picture and regions are ready (from the cache, or painted) before the page is opened.
        _ = Task.Delay(TimeSpan.FromSeconds(2)).ContinueWith(_ =>
        {
            _ = Controls.GalaxyBackdrop.Get();
            _ = EdVektor.Journal.GalaxyRegions.Get();
        }, TaskScheduler.Default);
        desktop.Exit += (_, _) =>
        {
            // Off the UI thread: the clients' last sends must not wait for it.
            Task.Run(() => connections.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(5));
            journal.Dispose();
            stallWatch.Dispose();
            main.Voice.Dispose();
            main.Overlays.Dispose();
            settings.Save();
        };
        window.Show();
    }

    private static void ExitWithLauncher(IClassicDesktopStyleApplicationLifetime desktop)
    {
        try
        {
            if (Win32.GetParentProcessId() is not { } parentId) return;
            var parent = System.Diagnostics.Process.GetProcessById(parentId);
            if (!parent.ProcessName.Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return;

            parent.EnableRaisingEvents = true;
            parent.Exited += (_, _) => Dispatcher.UIThread.Post(() => desktop.Shutdown());
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Parent already gone or not accessible; nothing to follow.
        }
    }
}
