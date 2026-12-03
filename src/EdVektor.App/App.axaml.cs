using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.App.Themes;
using EdVektor.App.ViewModels;
using EdVektor.App.Views;

namespace EdVektor.App;

public partial class App : Application
{
    // Made first: the theme is read from the settings before any style or window is made.
    private SettingsStore? _settings;

    /// <summary>The theme this run uses (Settings › Themes; a change takes effect at the next start).</summary>
    public static AppTheme CurrentTheme { get; private set; } = AppThemes.Vektor;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        _settings = new SettingsStore();
        CurrentTheme = AppThemes.ByKey(_settings.Current.Theme);
        var app = new Uri("avares://EdVektor/");
        // The theme's colours first, then the styles that use them.
        if (CustomTheme.IsCustom(CurrentTheme.Key))
        {
            // A theme of your own lies on top of Vektor (the later dictionary wins), so a key it lacks still has a colour.
            Resources.MergedDictionaries.Insert(0, new ResourceInclude(app) { Source = AppThemes.Vektor.Source });
            // A file with a mistake: Vektor this time (Settings › Themes shows the mistake on the theme's card).
            var (colours, _) = CustomTheme.Load(CurrentTheme.Key);
            if (colours is not null) Resources.MergedDictionaries.Insert(1, colours);
            else CurrentTheme = AppThemes.Vektor;
        }
        else Resources.MergedDictionaries.Insert(0, new ResourceInclude(app) { Source = CurrentTheme.Source });
        RequestedThemeVariant = CurrentTheme.Light ? ThemeVariant.Light : ThemeVariant.Dark;
        Styles.Add(new StyleInclude(app) { Source = new Uri("avares://EdVektor/Theme/Styles.axaml") });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Load times, slow handlers and freezes (status bar, perf-log.txt), from the very start.
            PerfLog.Instance = new PerfLog(Path.Combine(SavedState.Folder, "perf-log.txt"));
            var stallWatch = new StallWatch();

            // The main window opens at once with its loading cover up; everything else is made behind the cover, step by
            // step, each step drawn on it first. Settings come first: the window opens where it was last time.
            var settings = _settings ?? new SettingsStore();
            var window = new MainWindow();
            WindowPlacementKeeper.Attach(window, settings);
            Perf.TopLevelForFrames = window;
            desktop.MainWindow = window;
            // Closing the main window ends the app: the overlay windows must not keep it running.
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
            window.Opened += async (_, _) =>
            {
                Perf.LogSinceStart("App start › window with loading cover");
                await StartAsync(desktop, window, settings, stallWatch);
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

    /// <summary>The start, step by step behind the main window's loading cover; each step is drawn on it before it runs.</summary>
    private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window, SettingsStore settings,
        StallWatch stallWatch)
    {
        await window.CoverStepAsync("Opening the journal", 0.03);
        var journal = new JournalService();
        using (Perf.Activity("Start: journal reader")) journal.Start(settings.Current.JournalFolder ?? EdVektor.Journal.JournalLocator.DefaultFolder());

        await window.CoverStepAsync("Connecting services", 0.07);
        var api = new ApiActivity();
        if (Environment.GetEnvironmentVariable("EDVEKTOR_DEMO_API") is { Length: > 0 }) api.StartDemo();
        Connections connections;
        using (Perf.Activity("Start: connections")) connections = new Connections(settings, journal, api);

        await window.CoverStepAsync("Preparing pages", 0.12);
        MainViewModel main;
        using (Perf.Activity("Start: services and pages")) main = new MainViewModel(settings, journal, api, connections);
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

        await window.CoverStepAsync("Building the window", 0.2);
        using (Perf.Activity("Start: main window")) window.DataContext = main;

        // Everything that can be made ahead is made now, under the cover: every page and tab, the market prices, the
        // galaxy map's picture and the overlays. A longer start, but nothing is built while you use the app.
        await window.PreloadPagesAsync(main.MakeAllPages(), 0.25, 0.8);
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
        // Only now may the game's view open pages by itself (System › App Contextuals).
        main.Contextuals.Start();
        // Finishes off an update just made and, if allowed, looks for a new version now and then (Settings › Updates).
        main.Updates.Start();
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
