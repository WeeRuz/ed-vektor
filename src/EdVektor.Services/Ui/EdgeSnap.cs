namespace EdVektor.Services.Ui;

/// <summary>The screen edge an overlay sits against.</summary>
public enum ScreenEdge { Right, Left, Top, Bottom }

/// <summary>Puts a window flush against the nearest edge of a screen (the toast strip).</summary>
public static class EdgeSnap
{
    /// <summary>
    /// Where <paramref name="window"/> goes: against the edge of <paramref name="screen"/> it is nearest to, kept inside
    /// the screen along that edge.
    /// </summary>
    public static (int X, int Y, ScreenEdge Edge) Place(ScreenRect window, ScreenRect screen)
    {
        var left = window.X - screen.X;
        var right = screen.X + screen.Width - (window.X + window.Width);
        var top = window.Y - screen.Y;
        var bottom = screen.Y + screen.Height - (window.Y + window.Height);
        // Ties go to the sides: a tall strip in a corner stays at the side.
        var edge = ScreenEdge.Right;
        var best = right;
        if (left < best) (edge, best) = (ScreenEdge.Left, left);
        if (top < best) (edge, best) = (ScreenEdge.Top, top);
        if (bottom < best) edge = ScreenEdge.Bottom;

        var x = Math.Clamp(window.X, screen.X, Math.Max(screen.X, screen.X + screen.Width - window.Width));
        var y = Math.Clamp(window.Y, screen.Y, Math.Max(screen.Y, screen.Y + screen.Height - window.Height));
        switch (edge)
        {
            case ScreenEdge.Right: x = screen.X + screen.Width - window.Width; break;
            case ScreenEdge.Left: x = screen.X; break;
            case ScreenEdge.Top: y = screen.Y; break;
            case ScreenEdge.Bottom: y = screen.Y + screen.Height - window.Height; break;
        }
        return (x, y, edge);
    }
}
