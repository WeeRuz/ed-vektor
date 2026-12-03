using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.App.Themes;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Settings › Themes: every theme as a card with its colours. Choosing one saves it; it is used from the next start,
/// and the Restart button lights up until then.
/// </summary>
public sealed class ThemesViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly Action _shutdown;

    public ThemesViewModel(SettingsStore store, Action shutdown)
    {
        _store = store;
        _shutdown = shutdown;
        Themes = new ObservableCollection<ThemeOption>(AppThemes.All.Select(t => new ThemeOption(t, this)));
        RestartCommand = new RelayCommand(Restart);
        MakeOwnCommand = new RelayCommand(MakeOwn);
        EditOwnCommand = new RelayCommand(() => Open(CustomTheme.FilePath, folder: false));
        OpenFolderCommand = new RelayCommand(() => Open(CustomTheme.Folder, folder: true));
        CheckOwn();
        WatchOwn();
    }

    public ObservableCollection<ThemeOption> Themes { get; }

    // ---- My theme: a file of your own, like an overlay layout of your own ----

    /// <summary>my-theme.axaml exists (its card is in the list).</summary>
    public bool HasOwn => CustomTheme.Exists;
    public bool NoOwn => !HasOwn;

    public string OwnPath => CustomTheme.FilePath;

    public string OwnText => HasOwn
        ? "Your theme is in the file below. Open it in any text editor: the notes in it say what each colour paints. Save, choose My theme and restart."
        : $"Make a theme of your own. ED Vektor writes a copy of {Running.Name} to a file, with notes on what each colour paints. Change the colours in any text editor, then choose My theme and restart.";

    /// <summary>What is wrong with my-theme.axaml (shown in red), or null.</summary>
    public string? OwnError { get => _ownError; private set => Set(ref _ownError, value); }
    private string? _ownError;
    public bool HasOwnError => OwnError is not null;

    public RelayCommand MakeOwnCommand { get; }
    public RelayCommand EditOwnCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    private void MakeOwn()
    {
        try
        {
            Open(CustomTheme.Create(Running), folder: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OwnError = "Could not write the theme file: " + ex.Message;
            return;
        }
        CheckOwn();
    }

    /// <summary>Puts my theme's card in the list (or takes it out), and checks the file for mistakes.</summary>
    private void CheckOwn()
    {
        var own = CustomTheme.Theme();
        var old = Themes.FirstOrDefault(o => o.Theme.Key == CustomTheme.Key);
        if (old is not null) Themes.Remove(old);
        if (own is not null) Themes.Add(new ThemeOption(own, this));

        string? error = null;
        if (own is not null && CustomTheme.Load().Error is { } e) error = "Your theme file has a mistake, so ED Vektor would start with Vektor: " + e;
        OwnError = error;

        foreach (var option in Themes) option.Refresh();
        foreach (var n in new[] { nameof(HasOwn), nameof(NoOwn), nameof(OwnText), nameof(HasOwnError), nameof(Chosen), nameof(NeedsRestart), nameof(RestartText) })
            OnPropertyChanged(n);
    }

    private FileSystemWatcher? _watcher;
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(400) };

    /// <summary>Saving the file in an editor shows at once here: its card, a mistake in it, the Restart button.</summary>
    private void WatchOwn()
    {
        _settle.Tick += (_, _) => { _settle.Stop(); CheckOwn(); };
        try
        {
            Directory.CreateDirectory(CustomTheme.Folder);
            _watcher = new FileSystemWatcher(CustomTheme.Folder, "*.axaml")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            void Changed(object? _, FileSystemEventArgs __) => Dispatcher.UIThread.Post(() => { _settle.Stop(); _settle.Start(); });
            _watcher.Changed += Changed;
            _watcher.Created += Changed;
            _watcher.Deleted += Changed;
            _watcher.Renamed += (o, e) => Changed(o, e);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
        {
            // Without a watcher the tab still works; it just shows a change after the next start.
        }
    }

    private static void Open(string path, bool folder)
    {
        try
        {
            if (folder) Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not open {path}: {ex.Message}");
        }
    }

    /// <summary>The theme this run uses.</summary>
    public AppTheme Running => App.CurrentTheme;

    /// <summary>The theme the next start will use.</summary>
    public AppTheme Chosen => AppThemes.ByKey(_store.Current.Theme);

    /// <summary>Another theme is chosen than the one in use: a restart shows it.</summary>
    public bool NeedsRestart => Chosen != Running;

    public string RestartText => NeedsRestart
        ? Chosen.Key == Running.Key ? $"{Chosen.Name} has changed. Restart ED Vektor to see it." : $"{Chosen.Name} is chosen. Restart ED Vektor to use it."
        : $"{Running.Name} is in use. Choose another theme, then restart to use it.";

    public RelayCommand RestartCommand { get; }

    /// <summary>The restart failed to start a new copy (shown under the button).</summary>
    public string? RestartError { get => _restartError; private set => Set(ref _restartError, value); }
    private string? _restartError;

    internal void Choose(AppTheme theme)
    {
        _store.Current.Theme = theme.Key == AppThemes.Vektor.Key ? null : theme.Key;
        _store.Save();
        foreach (var option in Themes) option.Refresh();
        OnPropertyChanged(nameof(Chosen));
        OnPropertyChanged(nameof(NeedsRestart));
        OnPropertyChanged(nameof(RestartText));
    }

    /// <summary>
    /// Starts a new copy of the app and closes this one. The new copy waits for this one to close first (as after an
    /// update), so the two never write settings at the same time.
    /// </summary>
    private void Restart()
    {
        if (Environment.ProcessPath is not { } exe) { RestartError = "Could not find the app's program file. Close and start it yourself."; return; }
        try
        {
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
            // Started with `dotnet EDVektor.dll`: the program is dotnet, so pass the dll again.
            if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                && Environment.GetCommandLineArgs() is [var dll, ..] && dll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(dll);
            start.ArgumentList.Add(UpdateService.AfterUpdateArg);
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Process.Start(start);
            _shutdown();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            RestartError = $"Could not restart: {ex.Message}. Close and start ED Vektor yourself.";
        }
    }
}

/// <summary>One theme's card in Settings › Themes.</summary>
public sealed class ThemeOption(AppTheme theme, ThemesViewModel owner) : ObservableObject
{
    public AppTheme Theme { get; } = theme;
    public string Name => Theme.Name;
    public string Summary => Theme.Summary;

    public IBrush WindowBrush { get; } = Swatch(theme.Window);
    public IBrush CardBrush { get; } = Swatch(theme.Card);
    public IBrush TextBrush { get; } = Swatch(theme.Text);
    public IBrush DimBrush { get; } = Swatch(theme.Dim);
    public IBrush AccentBrush { get; } = Swatch(theme.Accent);
    public IBrush InfoBrush { get; } = Swatch(theme.Info);

    // My theme's colours come from a file you write: a colour that doesn't read is grey on the card.
    private static SolidColorBrush Swatch(string colour) => new(Color.TryParse(colour, out var c) ? c : Colors.Gray);

    /// <summary>The theme this run uses.</summary>
    public bool IsRunning => Theme.Key == owner.Running.Key;

    /// <summary>The theme the next start uses.</summary>
    public bool IsChosen => Theme.Key == owner.Chosen.Key;

    public string StateText => (IsRunning, IsChosen) switch
    {
        (true, true) when owner.NeedsRestart => "Changed: restart to see it",
        (true, true) => "In use",
        (true, false) => "In use until restart",
        (false, true) => "Chosen: restart to use",
        _ => "",
    };

    public RelayCommand ChooseCommand { get; } = new(() => owner.Choose(theme));

    internal void Refresh()
    {
        OnPropertyChanged(nameof(IsChosen));
        OnPropertyChanged(nameof(StateText));
    }
}
