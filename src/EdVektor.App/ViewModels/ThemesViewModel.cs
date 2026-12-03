using System.Diagnostics;
using Avalonia.Media;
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
        Themes = AppThemes.All.Select(t => new ThemeOption(t, this)).ToList();
        RestartCommand = new RelayCommand(Restart);
    }

    public IReadOnlyList<ThemeOption> Themes { get; }

    /// <summary>The theme this run uses.</summary>
    public AppTheme Running => App.CurrentTheme;

    /// <summary>The theme the next start will use.</summary>
    public AppTheme Chosen => AppThemes.ByKey(_store.Current.Theme);

    /// <summary>Another theme is chosen than the one in use: a restart shows it.</summary>
    public bool NeedsRestart => Chosen != Running;

    public string RestartText => NeedsRestart
        ? $"{Chosen.Name} is chosen. Restart ED Vektor to use it."
        : $"{Running.Name} is in use. Choose another theme, then restart to use it.";

    public RelayCommand RestartCommand { get; }

    /// <summary>The restart failed to start a new copy (shown under the button).</summary>
    public string? RestartError { get => _restartError; private set => Set(ref _restartError, value); }
    private string? _restartError;

    internal void Choose(AppTheme theme)
    {
        _store.Current.Theme = theme == AppThemes.Vektor ? null : theme.Key;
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

    public IBrush WindowBrush { get; } = new SolidColorBrush(Color.Parse(theme.Window));
    public IBrush CardBrush { get; } = new SolidColorBrush(Color.Parse(theme.Card));
    public IBrush TextBrush { get; } = new SolidColorBrush(Color.Parse(theme.Text));
    public IBrush DimBrush { get; } = new SolidColorBrush(Color.Parse(theme.Dim));
    public IBrush AccentBrush { get; } = new SolidColorBrush(Color.Parse(theme.Accent));
    public IBrush InfoBrush { get; } = new SolidColorBrush(Color.Parse(theme.Info));

    /// <summary>The theme this run uses.</summary>
    public bool IsRunning => Theme == owner.Running;

    /// <summary>The theme the next start uses.</summary>
    public bool IsChosen => Theme == owner.Chosen;

    public string StateText => (IsRunning, IsChosen) switch
    {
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
