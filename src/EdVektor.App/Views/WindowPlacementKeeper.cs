using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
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

    // Saves a moment after the window stops moving, so the place is kept even if the app is killed
    // (Ctrl+C in Git Bash, stopping it from an IDE) and never gets to close normally. The wait also
    // lets Windows finish maximising before the state is read: it moves the window first.
    private readonly DispatcherTimer _saveSoon;

    private WindowPlacementKeeper(Window window, SettingsStore settings)
    {
        _window = window;
        _settings = settings;
        _saveSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveSoon.Tick += (_, _) =>
        {
            _saveSoon.Stop();
            if (Store()) _settings.Save();
        };
    }

    /// <summary>Call before the window is shown.</summary>
    public static void Attach(Window window, SettingsStore settings)
    {
        var keeper = new WindowPlacementKeeper(window, settings);
        keeper.Restore();
        window.PositionChanged += (_, _) => keeper.Changed();
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.ClientSizeProperty || e.Property == Window.WindowStateProperty) keeper.Changed();
        };
        window.Opened += (_, _) => keeper.Changed();
        window.Closing += (_, _) =>
        {
            keeper._saveSoon.Stop();
            keeper.Store();
        };
    }

    private void Changed()
    {
        _saveSoon.Stop();
        _saveSoon.Start();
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
                FollowMaximised();
                break;
            // Minimised: keep what it was before, so it comes back as it was.
        }
    }

    /// <summary>
    /// A maximised window dragged (or Win+Shift+arrow'd) to another monitor stays maximised there, but the place it
    /// returns to was still on the first monitor, so it opened there next time. Move that place along with it.
    /// </summary>
    private void FollowMaximised()
    {
        if (!_haveNormal) return;
        var screens = _window.Screens;
        var scaling = _window.RenderScaling;
        var size = new PixelSize((int)(_window.ClientSize.Width * scaling), (int)(_window.ClientSize.Height * scaling));
        var now = screens.ScreenFromPoint(new PixelPoint(_window.Position.X + size.Width / 2, _window.Position.Y + size.Height / 2));
        var normalSize = new PixelSize((int)Math.Round(_normalSize.Width * scaling), (int)Math.Round(_normalSize.Height * scaling));
        var normal = new ScreenRect(_normalPosition.X, _normalPosition.Y, normalSize.Width, normalSize.Height);
        var was = screens.All.MaxBy(s => Rect(s.WorkingArea).OverlapArea(normal));
        if (now is null || was is null || now.Equals(was) || Rect(now.WorkingArea) == Rect(was.WorkingArea)) return;
        var moved = WindowPlacementFit.MoveTo(normal, Rect(was.WorkingArea), Rect(now.WorkingArea));
        _normalPosition = new PixelPoint(moved.X, moved.Y);
    }

    private static ScreenRect Rect(PixelRect r) => new(r.X, r.Y, r.Width, r.Height);

    /// <summary>Puts the current placement in the settings; true when it changed.</summary>
    private bool Store()
    {
        Track();
        var saved = _settings.Current.Window ?? new WindowPlacement();
        var before = (saved.X, saved.Y, saved.Width, saved.Height, saved.Maximized, _settings.Current.Window is null);
        if (_haveNormal)
        {
            saved.X = _normalPosition.X;
            saved.Y = _normalPosition.Y;
            saved.Width = Math.Round(_normalSize.Width);
            saved.Height = Math.Round(_normalSize.Height);
        }
        saved.Maximized = _maximized;
        _settings.Current.Window = saved;
        return before != (saved.X, saved.Y, saved.Width, saved.Height, saved.Maximized, false);
    }
}
