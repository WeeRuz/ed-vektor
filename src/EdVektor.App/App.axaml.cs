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
            // Settings first: the loading window opens where the main window was (on that monitor).
            var settings = new SettingsStore();
            var splash = new SplashWindow();
            splash.PlaceLikeMainWindow(settings);
            desktop.MainWindow = splash;
            splash.Opened += async (_, _) =>
            {
                Perf.LogSinceStart("App start › loading window");
                await StartAsync(desktop, splash, settings, stallWatch);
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
    private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, SplashWindow splash, SettingsStore settings,
        StallWatch stallWatch)
    {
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

        await splash.StepAsync("Drawing", 0.8);
        // Closing the main window ends the app: the overlay windows must not keep it running.
        desktop.MainWindow = window;
        desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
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
        var opened = new TaskCompletionSource();
        window.Opened += (_, _) => opened.TrySetResult();
        window.Show();
        await opened.Task;
        splash.Close();

        // Everything that can be made ahead is made now, under the window's loading cover: every page and tab, the
        // market prices, the galaxy map's picture and the overlays. A longer start, but nothing is built while you use it.
        await window.PreloadPagesAsync(main.MakeAllPages(), 0.0, 0.8);
        await window.CoverStepAsync("Reading market prices", 0.8);
        await connections.PricesLoaded;
        await window.CoverStepAsync("Painting the galaxy map", 0.85);
        await Task.Run(() =>
        {
            _ = Controls.GalaxyBackdrop.Get();
            _ = EdVektor.Journal.GalaxyRegions.Get();
        });
        await window.CoverStepAsync("Opening overlays", 0.92);
        using (Perf.Activity("Start: overlays")) main.Overlays.Start(window);
        await window.CoverStepAsync("Tidying up memory", 0.97);
        // Making every page leaves a lot of short-lived garbage: clear it out now, under the cover, rather than as
        // pauses later. Compacting hands the freed memory back to Windows.
        using (Perf.Activity("Start: tidying memory"))
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }
        await window.CoverStepAsync("Ready", 1);
        window.Reveal();
        Perf.FinishStartup(main.PageName());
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
