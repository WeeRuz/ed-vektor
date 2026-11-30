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

    // Where Restore put the window (pixels, and its size in window units), to put it there again once it is shown.
    private PixelPoint? _target;
    private Size _targetSize;
    private bool _targetMaximized;

    // False until the window has been shown and put back in place: nothing is saved before that, so a place Windows
    // gave the window on its own for a moment is never kept.
    private bool _settled;

    // Saves a moment after the window stops moving, so the place is kept even if the app is killed
    // (Ctrl+C in Git Bash, stopping it from an IDE) and never gets to close normally. The wait also
    // lets Windows finish maximising before the state is read: it moves the window first.
    private readonly DispatcherTimer _saveSoon;

    // How long after the window is shown it is still put back if something moves it (Windows may do so more than once).
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(2);

    // window-log.txt next to settings.json: what was saved, the monitors, where the window was put and where it ended
    // up. For finding out why a window did not open where it was left, on a PC we cannot test on.
    private readonly string _logPath;

    private WindowPlacementKeeper(Window window, SettingsStore settings)
    {
        _window = window;
        _settings = settings;
        _logPath = Path.Combine(settings.Folder, "window-log.txt");
        _saveSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveSoon.Tick += (_, _) =>
        {
            _saveSoon.Stop();
            if (Store())
            {
                _settings.Save();
                Log($"saved {SavedText()}");
            }
        };
    }

    /// <summary>Call before the window is shown.</summary>
    public static void Attach(Window window, SettingsStore settings)
    {
        var keeper = new WindowPlacementKeeper(window, settings);
        keeper.Restore();
        window.PositionChanged += (_, _) =>
        {
            // Moved during the first moments after it was shown: not by you (it is under the loading cover), so back.
            if (!keeper._settled && keeper._shown) keeper.PutBack("moved while settling");
            keeper.Changed();
        };
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.ClientSizeProperty || e.Property == Window.WindowStateProperty) keeper.Changed();
        };
        window.Opened += (_, _) =>
        {
            // Windows moves a new window to the monitor the app was started from (the taskbar or Start menu you clicked)
            // the first time it is shown, whatever place it was given before. So put it back now, and again whenever it
            // is moved in the next couple of seconds.
            keeper._shown = true;
            keeper.Log($"shown at {keeper.Describe()}");
            keeper.PutBack("shown");
            var settle = new DispatcherTimer { Interval = SettleTime };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                keeper.PutBack("settle");
                keeper._settled = true;
                keeper.Log($"settled at {keeper.Describe()}");
                keeper.Changed();
            };
            settle.Start();
        };
        window.Closing += (_, _) =>
        {
            keeper._saveSoon.Stop();
            keeper.Store();
            keeper.Log($"closing at {keeper.Describe()}; saved {keeper.SavedText()}");
        };
    }

    private bool _shown;

    private void Changed()
    {
        _saveSoon.Stop();
        _saveSoon.Start();
    }

    private void Restore()
    {
        Log("---- start");
        foreach (var screen in _window.Screens.All)
            Log($"screen {(screen.IsPrimary ? "primary " : "")}bounds {screen.Bounds} work {screen.WorkingArea} scaling {screen.Scaling}");
        Log($"saved {SavedText()}");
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
            _target = new PixelPoint(fit.X, fit.Y);
            _targetSize = new Size(_window.Width, _window.Height);
            _targetMaximized = saved.Maximized;
            Log($"restore to {fit} (scaling {scaling}), size {_targetSize.Width}x{_targetSize.Height}");
            // This is the place it returns to from maximised. Known from the start, so a window that stays maximised
            // all session and is moved to another monitor while maximised takes it along (FollowMaximised).
            _normalPosition = _target.Value;
            _normalSize = _targetSize;
            _haveNormal = true;
        }
        else if (saved.Width > 0 && saved.Height > 0)
        {
            Log($"saved place {wanted} is on no monitor: centred");
            // The monitor it was on is gone: keep the size, centre it on the main monitor.
            _window.Width = Math.Max(_window.MinWidth, saved.Width);
            _window.Height = Math.Max(_window.MinHeight, saved.Height);
        }

        if (saved.Maximized) _window.WindowState = WindowState.Maximized;
    }

    /// <summary>Puts the shown window back where Restore placed it, if Windows has moved it to another place.</summary>
    private void PutBack(string why)
    {
        // Not from inside its own move, and only a few times: if Windows keeps it elsewhere, leave it there.
        if (_target is not { } target || _settled || _puttingBack || _putBacks >= 5) return;
        _puttingBack = true;
        try { PutBackTo(target, why); }
        finally { _puttingBack = false; }
    }

    private bool _puttingBack;
    private int _putBacks;

    private void PutBackTo(PixelPoint target, string why)
    {
        switch (_window.WindowState)
        {
            case WindowState.Normal when _window.Position != target:
                Log($"put back ({why}): was {Describe()}");
                _putBacks++;
                _window.Position = target;
                _window.Width = _targetSize.Width;
                _window.Height = _targetSize.Height;
                break;
            case WindowState.Maximized when _targetMaximized && !OnScreenOf(target):
                // Maximised on the wrong monitor: restore, move, maximise again (on the monitor it is on now).
                Log($"put back maximised ({why}): was {Describe()}");
                _putBacks++;
                _window.WindowState = WindowState.Normal;
                _window.Position = target;
                _window.Width = _targetSize.Width;
                _window.Height = _targetSize.Height;
                _window.WindowState = WindowState.Maximized;
                break;
        }
    }

    /// <summary>The window's middle is on the same monitor as <paramref name="point"/>.</summary>
    private bool OnScreenOf(PixelPoint point)
    {
        var scaling = _window.RenderScaling;
        var middle = new PixelPoint(_window.Position.X + (int)(_window.ClientSize.Width * scaling / 2),
            _window.Position.Y + (int)(_window.ClientSize.Height * scaling / 2));
        var here = _window.Screens.ScreenFromPoint(middle);
        var there = _window.Screens.ScreenFromPoint(point);
        return here is not null && there is not null && Rect(here.Bounds) == Rect(there.Bounds);
    }

    private void Track()
    {
        if (!_settled) return;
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
        Log($"maximised on another monitor: place to return to moved to {_normalPosition}");
    }

    private static ScreenRect Rect(PixelRect r) => new(r.X, r.Y, r.Width, r.Height);

    /// <summary>Puts the current placement in the settings; true when it changed.</summary>
    private bool Store()
    {
        // Closed before it was shown and put back: keep what was saved.
        if (!_settled) return false;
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

    private string Describe() =>
        $"{_window.Position} {_window.ClientSize.Width:0}x{_window.ClientSize.Height:0} {_window.WindowState} scaling {_window.RenderScaling}";

    private string SavedText() => _settings.Current.Window is { } w
        ? $"{w.X},{w.Y} {w.Width:0}x{w.Height:0}{(w.Maximized ? " maximised" : "")}"
        : "nothing";

    private void Log(string line)
    {
        try
        {
            var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}";
            var lines = File.Exists(_logPath) ? File.ReadAllLines(_logPath).TakeLast(299).ToList() : [];
            lines.Add(text);
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            File.WriteAllLines(_logPath, lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A log line is not worth failing for.
        }
    }
}
