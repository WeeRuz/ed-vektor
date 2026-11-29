using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace EdVektor.App.Overlays;

/// <summary>
/// One overlay on screen: a frameless, transparent, always-on-top window over the game. Locked (normal), mouse clicks
/// go straight through to the game and the window never takes focus. While overlays are being moved (edit mode) it
/// gets a frame and its name, can be dragged, and the mouse wheel makes it bigger or smaller.
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly IOverlayHost _entry;
    private readonly LayoutTransformControl _scaler = new();
    private readonly ContentControl _host = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border _frame;
    private readonly Border _tag;
    private readonly TextBlock _tagText;
    private readonly DispatcherTimer _topmost;
    private IntPtr _hwnd;
    private bool _editing;
    private bool _shown = true;

    public OverlayWindow(IOverlayHost entry)
    {
        _entry = entry;
        Title = "ED Vektor overlay: " + entry.Title;
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _tagText = new TextBlock { FontSize = 11, Text = entry.Title.ToUpperInvariant() + "  ·  drag to move, wheel to resize" };
        _tagText.Bind(TextBlock.FontFamilyProperty, this.GetResourceObservable("LabelFont"));
        _tagText.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("OnAccentBrush"));
        // Inside the overlay's own area (top-left, over its content), so moving it never makes the window taller.
        _tag = new Border
        {
            Padding = new Thickness(6, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(1), Child = _tagText, IsVisible = false, IsHitTestVisible = false,
        };
        _tag.Bind(Border.BackgroundProperty, this.GetResourceObservable("AccentBrush"));

        _scaler.Child = _host;
        // The frame's border is always there (transparent when locked), so the size is the same moved or not.
        _frame = new Border { Padding = new Thickness(2), BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Child = _scaler };
        Content = new Panel { Children = { _frame, _tag } };

        _topmost = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        // The game (and Windows) sometimes push other windows above a topmost one: put it back on top now and then.
        _topmost.Tick += (_, _) => ReassertTopmost();

        PositionChanged += (_, _) => { if (_editing) entry.Moved(Position); };
        Rebuild();
        ApplyLook();
    }

    /// <summary>Builds the overlay's content again from its layout (after the layout file changed).</summary>
    public void Rebuild()
    {
        if (_entry.Build() is not { } content) return;
        _host.Content = content;
        ApplyBackground();
    }

    /// <summary>The opacity setting fades the panel behind the overlay, not what is written on it.</summary>
    private void ApplyBackground()
    {
        var opacity = _entry.Settings.Opacity;
        if (_host.Content is Panel list && _entry is OverlayList) OverlayLook.ApplyBackgroundToChildren(list, opacity);
        else OverlayLook.ApplyBackground(_host.Content as Control, opacity);
    }

    /// <summary>Size and opacity from the settings.</summary>
    public void ApplyLook()
    {
        var s = _entry.Settings;
        _scaler.LayoutTransform = new ScaleTransform(s.Scale, s.Scale);
        ApplyBackground();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (OperatingSystem.IsWindows() && TryGetPlatformHandle()?.Handle is { } hwnd)
        {
            _hwnd = hwnd;
            _topmost.Start();
            Win32Properties.AddWndProcHookCallback(this, SnapHook);
        }
        SetEditing(_editing);
        SetShown(_shown);
        if (_entry.SnapToEdge)
        {
            // Its size is known once laid out; a new size (bigger, more toasts) keeps it flush against its edge.
            Dispatcher.UIThread.Post(_entry.Snap, DispatcherPriority.Loaded);
            SizeChanged += (_, _) => Dispatcher.UIThread.Post(_entry.Snap, DispatcherPriority.Loaded);
        }
    }

    /// <summary>
    /// While Windows drags it, the window is held against the nearest screen edge (WM_MOVING lets the rectangle be
    /// changed on the way); when the drag ends it is saved and the edge told (WM_EXITSIZEMOVE).
    /// </summary>
    private IntPtr SnapHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const uint WM_MOVING = 0x0216, WM_EXITSIZEMOVE = 0x0232;
        if (msg == WM_MOVING && lParam != IntPtr.Zero)
        {
            var r = System.Runtime.InteropServices.Marshal.PtrToStructure<OverlayWin32.RECT>(lParam);
            var size = new PixelSize(r.Right - r.Left, r.Bottom - r.Top);
            // Only edge overlays are held while dragged; the 5 px grid is applied when the mouse is let go
            // (snapping on the way made the window lag behind the mouse, WeeRuz 2026-11-24).
            if (!_entry.SnapToEdge) return IntPtr.Zero;
            var centre = new PixelPoint(r.Left + size.Width / 2, r.Top + size.Height / 2);
            if ((Screens.ScreenFromPoint(centre) ?? Screens.Primary) is { } screen)
            {
                var b = screen.Bounds;
                var place = EdVektor.Services.Ui.EdgeSnap.Place(new EdVektor.Services.Ui.ScreenRect(r.Left, r.Top, size.Width, size.Height),
                    new EdVektor.Services.Ui.ScreenRect(b.X, b.Y, b.Width, b.Height));
                r = new OverlayWin32.RECT { Left = place.X, Top = place.Y, Right = place.X + size.Width, Bottom = place.Y + size.Height };
                System.Runtime.InteropServices.Marshal.StructureToPtr(r, lParam, false);
                handled = true;
                return new IntPtr(1);
            }
        }
        else if (msg == WM_EXITSIZEMOVE && _editing)
        {
            Dispatcher.UIThread.Post(SnapToGrid);
        }
        return IntPtr.Zero;
    }

    /// <summary>Overlays move in steps of this many screen pixels (WeeRuz 2026-11-24), so they line up easily.</summary>
    public const int GridStep = 5;

    /// <summary>
    /// The drag ended: onto the 5 px grid, then (edge overlays) flush against the nearest edge, and an overlay dropped
    /// on the overlay list goes into it.
    /// </summary>
    private void SnapToGrid()
    {
        var grid = Grid(Position);
        if (grid != Position) Position = grid;
        _entry.Snap();
        _entry.Dropped(this);
    }

    /// <summary>This window's place and size in screen pixels.</summary>
    internal PixelRect ScreenRect =>
        new(Position, new PixelSize((int)Math.Ceiling(Bounds.Width * RenderScaling), (int)Math.Ceiling(Bounds.Height * RenderScaling)));

    internal static PixelPoint Grid(PixelPoint p) =>
        new((int)Math.Round(p.X / (double)GridStep) * GridStep, (int)Math.Round(p.Y / (double)GridStep) * GridStep);

    protected override void OnClosed(EventArgs e)
    {
        _topmost.Stop();
        base.OnClosed(e);
    }

    /// <summary>Edit mode: a frame, its name, dragging and the wheel. Otherwise clicks go through.</summary>
    public void SetEditing(bool editing)
    {
        _editing = editing;
        _tag.IsVisible = editing;
        if (editing)
        {
            _frame.Bind(Border.BorderBrushProperty, this.GetResourceObservable("AccentBrush"));
            _frame.Background = new SolidColorBrush(Color.FromArgb(0x30, 0x3D, 0xD9, 0xEB));
        }
        else
        {
            _frame.BorderBrush = Brushes.Transparent;
            _frame.Background = null;
        }
        SetClickThrough(!editing);
    }

    /// <summary>Shows or hides the window without taking focus from the game.</summary>
    public void SetShown(bool shown)
    {
        _shown = shown;
        if (_hwnd != IntPtr.Zero)
        {
            OverlayWin32.ShowWindow(_hwnd, shown ? OverlayWin32.SW_SHOWNOACTIVATE : OverlayWin32.SW_HIDE);
            if (shown) ReassertTopmost();
        }
        else if (IsVisible != shown)
        {
            if (shown) Show(); else Hide();
        }
    }

    private void SetClickThrough(bool on)
    {
        if (_hwnd == IntPtr.Zero) return;
        var ex = (long)OverlayWin32.GetWindowLongPtr(_hwnd, OverlayWin32.GWL_EXSTYLE);
        var wasLayered = (ex & OverlayWin32.WS_EX_LAYERED) != 0;
        ex |= OverlayWin32.WS_EX_LAYERED | OverlayWin32.WS_EX_TOOLWINDOW | OverlayWin32.WS_EX_NOACTIVATE;
        ex = on ? ex | OverlayWin32.WS_EX_TRANSPARENT : ex & ~OverlayWin32.WS_EX_TRANSPARENT;
        OverlayWin32.SetWindowLongPtr(_hwnd, OverlayWin32.GWL_EXSTYLE, new IntPtr(ex));
        // A layered window stays invisible until its attributes are set once. Per-pixel transparency still comes
        // from Avalonia.
        if (!wasLayered) OverlayWin32.SetLayeredWindowAttributes(_hwnd, 0, 255, OverlayWin32.LWA_ALPHA);
        OverlayWin32.SetWindowPos(_hwnd, OverlayWin32.HWND_TOPMOST, 0, 0, 0, 0,
            OverlayWin32.SWP_NOMOVE | OverlayWin32.SWP_NOSIZE | OverlayWin32.SWP_NOACTIVATE | OverlayWin32.SWP_FRAMECHANGED);
    }

    private void ReassertTopmost()
    {
        if (_hwnd != IntPtr.Zero && _shown)
            OverlayWin32.SetWindowPos(_hwnd, OverlayWin32.HWND_TOPMOST, 0, 0, 0, 0,
                OverlayWin32.SWP_NOMOVE | OverlayWin32.SWP_NOSIZE | OverlayWin32.SWP_NOACTIVATE);
    }

    // Dragging by hand where the system's own move (BeginMoveDrag) is not there (Linux without a window manager).
    private PixelPoint? _dragFrom;
    private PixelPoint _dragStart;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!_editing || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (OperatingSystem.IsWindows())
        {
            BeginMoveDrag(e);
            return;
        }
        _dragFrom = this.PointToScreen(e.GetPosition(this));
        _dragStart = Position;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from) return;
        var now = this.PointToScreen(e.GetPosition(this));
        Position = Grid(new PixelPoint(_dragStart.X + now.X - from.X, _dragStart.Y + now.Y - from.Y));
        if (_entry.SnapToEdge && _entry.SnapPlace(this) is { } snap) Position = snap;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragFrom is null) return;
        _dragFrom = null;
        e.Pointer.Capture(null);
        SnapToGrid();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!_editing || e.Delta.Y == 0) return;
        _entry.SetScale(_entry.Settings.Scale + (e.Delta.Y > 0 ? 0.05 : -0.05));
        e.Handled = true;
    }
}
