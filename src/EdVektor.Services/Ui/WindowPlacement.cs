namespace EdVektor.Services.Ui;

/// <summary>
/// Where the main window was when the app closed. Position is in screen pixels (top-left corner of
/// the window); size is in the window's own units (pixels / scaling). Maximized windows keep the
/// size and place they return to on Restore.
/// </summary>
public sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>A rectangle in screen pixels, such as a monitor's working area.</summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public int OverlapArea(ScreenRect other)
    {
        var w = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        var h = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        return w > 0 && h > 0 ? w * h : 0;
    }
}

public static class WindowPlacementFit
{
    /// <summary>How much of the window's top strip (its title bar) must be on a screen to be grabbable.</summary>
    public const int GrabWidth = 120, GrabHeight = 40;

    /// <summary>
    /// Fits a saved window onto the monitors there are now. Returns the rectangle (in pixels) to put
    /// the window at, or null when its title bar would be on no monitor (a monitor was unplugged or
    /// moved), in which case the window should just be centred. A window larger than the monitor
    /// it is mostly on is shrunk to fit and pulled inside it.
    /// </summary>
    /// <param name="window">The saved window, in pixels.</param>
    /// <param name="workingAreas">Each monitor's working area (without the taskbar), in pixels.</param>
    public static ScreenRect? Fit(ScreenRect window, IReadOnlyList<ScreenRect> workingAreas)
    {
        if (window.Width <= 0 || window.Height <= 0 || workingAreas.Count == 0) return null;

        var titleBar = new ScreenRect(window.X, window.Y, window.Width, Math.Min(GrabHeight, window.Height));
        var grabbable = workingAreas.Any(a =>
        {
            var w = Math.Min(titleBar.Right, a.Right) - Math.Max(titleBar.X, a.X);
            var h = Math.Min(titleBar.Bottom, a.Bottom) - Math.Max(titleBar.Y, a.Y);
            return w >= Math.Min(GrabWidth, window.Width) && h >= Math.Min(GrabHeight, window.Height) / 2;
        });
        if (!grabbable) return null;

        var home = workingAreas.MaxBy(a => a.OverlapArea(window));
        var width = Math.Min(window.Width, home.Width);
        var height = Math.Min(window.Height, home.Height);
        var x = Math.Clamp(window.X, home.X, home.Right - width);
        var y = Math.Clamp(window.Y, home.Y, home.Bottom - height);
        return new ScreenRect(x, y, width, height);
    }

    /// <summary>
    /// The normal (restored) place of a window that was maximised and then moved to another monitor while maximised:
    /// the same place relative to the new monitor's working area, kept inside it. Restore (and the next start) then
    /// open it on the monitor it was last on, not the one it was first maximised on.
    /// </summary>
    public static ScreenRect MoveTo(ScreenRect window, ScreenRect from, ScreenRect to)
    {
        var width = Math.Min(window.Width, to.Width);
        var height = Math.Min(window.Height, to.Height);
        var x = Math.Clamp(to.X + (window.X - from.X), to.X, to.Right - width);
        var y = Math.Clamp(to.Y + (window.Y - from.Y), to.Y, to.Bottom - height);
        return new ScreenRect(x, y, width, height);
    }
}
