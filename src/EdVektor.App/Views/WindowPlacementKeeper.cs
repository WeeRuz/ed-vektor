using Avalonia;
using Avalonia.Controls;
using EdVektor.App.Services;
using EdVektor.Services.Ui;

namespace EdVektor.App.Views;

/// <summary>
/// Remembers where the main window was, how big, and whether it was maximised, and puts it back
/// there on the next start. If that place is on a monitor that is no longer there, the window
/// opens centred instead.
/// </summary>
public sealed class WindowPlacementKeeper
{
    private readonly Window _window;
    private readonly SettingsStore _settings;

    // The last size and place while the window was neither maximised nor minimised: what Restore returns to.
    private PixelPoint _normalPosition;
    private Size _normalSize;
    private bool _haveNormal;
    private bool _maximized;

    private WindowPlacementKeeper(Window window, SettingsStore settings)
    {
        _window = window;
        _settings = settings;
    }

    /// <summary>Call before the window is shown.</summary>
    public static void Attach(Window window, SettingsStore settings)
    {
        var keeper = new WindowPlacementKeeper(window, settings);
        keeper.Restore();
        window.PositionChanged += (_, _) => keeper.Track();
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.ClientSizeProperty || e.Property == Window.WindowStateProperty) keeper.Track();
        };
        window.Opened += (_, _) => keeper.Track();
        window.Closing += (_, _) => keeper.Store();
    }

    private void Restore()
    {
        if (_settings.Current.Window is not { } saved) return;

        var areas = _window.Screens.All.Select(s => new ScreenRect(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height)).ToList();
        // Size is saved in the window's own units; the monitor it lands on decides the pixels.
        var scaling = _window.Screens.ScreenFromPoint(new PixelPoint(saved.X, saved.Y))?.Scaling ?? 1.0;
        var wanted = new ScreenRect(saved.X, saved.Y, (int)Math.Round(saved.Width * scaling), (int)Math.Round(saved.Height * scaling));

        if (WindowPlacementFit.Fit(wanted, areas) is { } fit)
        {
            _window.WindowStartupLocation = WindowStartupLocation.Manual;
            _window.Position = new PixelPoint(fit.X, fit.Y);
            _window.Width = Math.Max(_window.MinWidth, fit.Width / scaling);
            _window.Height = Math.Max(_window.MinHeight, fit.Height / scaling);
        }
        else if (saved.Width > 0 && saved.Height > 0)
        {
            // The monitor it was on is gone: keep the size, centre it on the main monitor.
            _window.Width = Math.Max(_window.MinWidth, saved.Width);
            _window.Height = Math.Max(_window.MinHeight, saved.Height);
        }

        if (saved.Maximized) _window.WindowState = WindowState.Maximized;
    }

    private void Track()
    {
        switch (_window.WindowState)
        {
            case WindowState.Normal:
                _normalPosition = _window.Position;
                _normalSize = _window.ClientSize;
                _haveNormal = _normalSize.Width > 0 && _normalSize.Height > 0;
                _maximized = false;
                break;
            case WindowState.Maximized or WindowState.FullScreen:
                _maximized = true;
                break;
            // Minimised: keep what it was before, so it comes back as it was.
        }
    }

    private void Store()
    {
        Track();
        var saved = _settings.Current.Window ?? new WindowPlacement();
        if (_haveNormal)
        {
            saved.X = _normalPosition.X;
            saved.Y = _normalPosition.Y;
            saved.Width = Math.Round(_normalSize.Width);
            saved.Height = Math.Round(_normalSize.Height);
        }
        saved.Maximized = _maximized;
        _settings.Current.Window = saved;
    }
}
