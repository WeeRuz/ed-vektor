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
            var settings = new SettingsStore();
            // Load times, slow handlers and freezes (status bar, perf-log.txt), from the very start.
            PerfLog.Instance = new PerfLog(Path.Combine(SavedState.Folder, "perf-log.txt"));
            var stallWatch = new StallWatch();
            var journal = new JournalService();
            using (Perf.Activity("Start: journal reader")) journal.Start(settings.Current.JournalFolder ?? EdVektor.Journal.JournalLocator.DefaultFolder());
            var api = new ApiActivity();
            if (Environment.GetEnvironmentVariable("EDVEKTOR_DEMO_API") is { Length: > 0 }) api.StartDemo();
            Connections connections;
            using (Perf.Activity("Start: connections")) connections = new Connections(settings, journal, api);
            MainViewModel main;
            using (Perf.Activity("Start: services and pages")) main = new MainViewModel(settings, journal, api, connections);
            MainWindow window;
            using (Perf.Activity("Start: main window")) window = new MainWindow { DataContext = main };
            WindowPlacementKeeper.Attach(window, settings);
            Perf.TopLevelForFrames = window;
            window.Opened += (_, _) => Perf.FinishStartup(((MainViewModel)window.DataContext!).PageName());
            desktop.MainWindow = window;
            // Closing the main window ends the app: the overlay windows must not keep it running.
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
            // The overlays open a moment after the window, so the first page is not kept waiting.
            window.Opened += (_, _) => DispatcherTimer.RunOnce(
                () =>
                {
                    using (Perf.Activity("Start: overlays")) (window.DataContext as MainViewModel)?.Overlays.Start(window);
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
                (window.DataContext as MainViewModel)?.Voice.Dispose();
                (window.DataContext as MainViewModel)?.Overlays.Dispose();
                settings.Save();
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
