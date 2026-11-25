using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace EdVektor.App.Overlays;

/// <summary>What an overlay window shows and where it keeps its place: one overlay, or the overlay list.</summary>
public interface IOverlayHost
{
    /// <summary>The name on its frame while it is moved.</summary>
    string Title { get; }

    /// <summary>Its place, size and opacity.</summary>
    OverlayItemSettings Settings { get; }

    /// <summary>It sits flush against a screen edge (the toasts).</summary>
    bool SnapToEdge { get; }

    /// <summary>A new copy of what it shows, bound to its data; null when there is no layout yet.</summary>
    Control? Build();

    /// <summary>The window was dragged here.</summary>
    void Moved(PixelPoint position);

    /// <summary>The window opened, changed size or was dropped: flush against its edge (edge overlays only).</summary>
    void Snap();

    /// <summary>A drag ended (after the 5 px grid and <see cref="Snap"/>).</summary>
    void Dropped(OverlayWindow window);

    /// <summary>Where it would go against its nearest edge while dragged by hand (edge overlays only).</summary>
    PixelPoint? SnapPlace(OverlayWindow window);

    void SetScale(double scale);
}

/// <summary>
/// The overlay list: the overlays that sit in it, one under the other in one window that grows and shrinks with
/// them, so they move together and never overlap (as in Elite Nexus). An overlay can be in the list or placed on its
/// own (its "In the overlay list" switch), and an overlay dropped on the list while moving goes into it at the place
/// it was dropped. The list has its own place, size and opacity.
/// </summary>
public sealed class OverlayList : IOverlayHost
{
    /// <summary>Screen pixels between two overlays in the list (one step of the 5 px grid).</summary>
    public const double Gap = 5;

    /// <summary>Settings key used by "move only this one" for the list itself.</summary>
    public const string Key = "overlay-list";

    /// <summary>Where the list first opens, as a fraction of the main screen's working area.</summary>
    public static readonly Point DefaultPlace = new(0.03, 0.30);

    private readonly OverlayManager _manager;
    private StackPanel? _shown;
    private string _built = "";

    internal OverlayList(OverlayManager manager) => _manager = manager;

    public string Title => "Overlay list";
    public OverlayItemSettings Settings => _manager.Settings.List;
    public bool SnapToEdge => false;

    public OverlayWindow? Window { get; internal set; }

    /// <summary>The overlays in the list, top first (switched on or not).</summary>
    public IReadOnlyList<OverlayEntry> Members => [.. _manager.Entries
        .Select((e, i) => (e, i))
        .Where(x => x.e.IsDocked)
        .OrderBy(x => x.e.Settings.Order).ThenBy(x => x.i)
        .Select(x => x.e)];

    /// <summary>The overlays the list shows now: in it, switched on and fitting the moment (Contextual settings).</summary>
    public IReadOnlyList<OverlayEntry> Shown => [.. Members.Where(e => e.Settings.Enabled && _manager.Fits(e))];

    /// <summary>What the list shows, so the window is only built anew when that changes.</summary>
    internal string Signature => string.Join(",", Shown.Select(e => e.Definition.Key));

    /// <summary>The window's content is out of date (an overlay joined, left or moved in it).</summary>
    internal bool NeedsRebuild => Window is not null && Signature != _built;

    public Control? Build()
    {
        _built = Signature;
        _shown = BuildPanel();
        return _shown;
    }

    /// <summary>
    /// The list as it looks in the game; <paramref name="all"/>: every overlay in it that is on, wherever you are in
    /// the game (the preview on System › HUD overlays).
    /// </summary>
    public StackPanel BuildPanel(bool all = false)
    {
        var panel = new StackPanel { Spacing = Gap, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var e in all ? Members.Where(m => m.Settings.Enabled) : Shown)
        {
            if (e.Layout.Build() is not { } c) continue;
            c.DataContext = e.Data;
            c.Tag = e;
            c.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(c);
        }
        return panel;
    }

    public void Moved(PixelPoint position)
    {
        Settings.X = position.X;
        Settings.Y = position.Y;
        _manager.SaveSoon();
    }

    public void Snap() { }

    public void Dropped(OverlayWindow window) { }

    public PixelPoint? SnapPlace(OverlayWindow window) => null;

    public void SetScale(double scale)
    {
        scale = Math.Round(Math.Clamp(scale, OverlayItemSettings.MinScale, OverlayItemSettings.MaxScale), 2);
        if (scale == Settings.Scale) return;
        Settings.Scale = scale;
        Window?.ApplyLook();
        _manager.SaveSoon();
        LookChanged?.Invoke();
    }

    public void SetOpacity(double opacity)
    {
        opacity = Math.Round(Math.Clamp(opacity, OverlayItemSettings.MinOpacity, 1.0), 2);
        if (opacity == Settings.Opacity) return;
        Settings.Opacity = opacity;
        Window?.ApplyLook();
        _manager.SaveSoon();
        LookChanged?.Invoke();
    }

    /// <summary>Size or opacity changed.</summary>
    public event Action? LookChanged;

    /// <summary>Back to where it first opened.</summary>
    public void ResetPlace()
    {
        Settings.X = Settings.Y = null;
        if (Window is { } w) w.Position = _manager.DefaultListPosition();
        _manager.SaveSoon();
    }

    /// <summary>
    /// Where in the list an overlay dropped at <paramref name="dropped"/> (screen pixels) goes: before the first shown
    /// overlay whose middle is below the dropped overlay's top edge. Null when it was not dropped on the list.
    /// </summary>
    internal int? DropIndex(PixelRect dropped)
    {
        if (Window is not { IsVisible: true } w || _shown is null) return null;
        var list = w.ScreenRect;
        // Dropped on it: the middle of the overlay's top edge lies on the list (or just around it, a gap's width).
        var probe = new PixelPoint(dropped.X + dropped.Width / 2, dropped.Y);
        var near = new PixelRect(list.X - 20, list.Y - 20, list.Width + 40, list.Height + 40);
        if (!near.Contains(probe)) return null;
        var shown = _shown.Children.Select(c => c.Tag).OfType<OverlayEntry>().ToList();
        var index = shown.Count;
        for (var i = 0; i < _shown.Children.Count; i++)
        {
            var c = _shown.Children[i];
            if (c.TranslatePoint(new Point(0, c.Bounds.Height / 2), w) is not { } mid) continue;
            if (probe.Y < w.PointToScreen(mid).Y)
            {
                index = i;
                break;
            }
        }
        return index;
    }
}
