using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using EdHelper.App.Services;
using EdHelper.App.ViewModels;
using EdHelper.App.Views;

namespace EdHelper.App;

public partial class App : Application
{
    /// <summary>The themes in Theme/Directions. The first is the default.</summary>
    public static readonly string[] Themes = ["Vektor", "Nebulosa", "Signal"];

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // Theme first, then the styles that use it. EDHELPER_THEME picks another theme for a run.
        var name = Environment.GetEnvironmentVariable("EDHELPER_THEME");
        var theme = Themes.FirstOrDefault(t => t.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Themes[0];
        var baseUri = new Uri("avares://EdHelper/");
        Resources.MergedDictionaries.Add(new ResourceInclude(baseUri) { Source = new Uri($"avares://EdHelper/Theme/Directions/{theme}.axaml") });
        Styles.Add(new StyleInclude(baseUri) { Source = new Uri("avares://EdHelper/Theme/Styles.axaml") });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = new SettingsStore();
            var journal = new JournalService();
            journal.Start(settings.Current.JournalFolder ?? EdHelper.Journal.JournalLocator.DefaultFolder());
            desktop.MainWindow = new MainWindow { DataContext = new MainViewModel(settings, journal) };
            desktop.Exit += (_, _) =>
            {
                journal.Dispose();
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
