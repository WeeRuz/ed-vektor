using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Controls;

/// <summary>
/// Lays out the orrery: draws the orbits and puts each body (a child whose data is an <see cref="OrreryItem"/>) where
/// its orbit has it. The whole system fits at first; the wheel zooms round the pointer, dragging moves, a double-click
/// fits it again. Only the distances zoom: discs and names stay the same size, so a crowd of moons opens up.
/// </summary>
public sealed class OrreryPanel : Panel
{
    public static readonly StyledProperty<Orrery?> OrreryProperty = AvaloniaProperty.Register<OrreryPanel, Orrery?>(nameof(Orrery));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<OrreryPanel, IBrush?>(nameof(Stroke));

    /// <summary>Zoom in until the layout is drawn at least this large (its own units are close to pixels).</summary>
    private const double MaxScale = 4;

    private double MaxZoom => Math.Max(40, MaxScale / Math.Max(_fit?.Scale ?? 1, 1e-6));
    private const double Edge = 24;
    private double _zoom = 1;
    private Vector _pan;
    private Point? _dragFrom;

    static OrreryPanel()
    {
        StrokeProperty.Changed.AddClassHandler<OrreryPanel>((p, _) => p._orbits?.InvalidateVisual());
        OrreryProperty.Changed.AddClassHandler<OrreryPanel>((p, e) =>
        {
            if (e.OldValue is Orrery old) old.Moved -= p.OnMoved;
            if (e.NewValue is Orrery now) now.Moved += p.OnMoved;
            // A new system, or the same one rebuilt: keep the view unless the size changed a lot.
            if (e.OldValue is not Orrery o || e.NewValue is not Orrery n || Math.Abs(o.Size - n.Size) > o.Size * 0.25)
            {
                p._zoom = 1;
                p._pan = default;
            }
            p.OnMoved();
        });
    }

    private readonly OrbitLayer _orbits;
    private readonly ShipLayer _ship;

    public OrreryPanel()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;
        // The orbits, under the bodies (a Panel draws nothing of its own but its background).
        _orbits = new OrbitLayer(this) { IsHitTestVisible = false, ZIndex = -1 };
        VisualChildren.Insert(0, _orbits);
        // Your ship, over the bodies.
        _ship = new ShipLayer(this) { IsHitTestVisible = false, ZIndex = 10 };
        VisualChildren.Add(_ship);
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
    }

    public Orrery? Orrery { get => GetValue(OrreryProperty); set => SetValue(OrreryProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    private void OnMoved()
    {
        ClearPlaces();
        InvalidateArrange();
        _orbits.InvalidateVisual();
        _ship.InvalidateVisual();
    }

    private double Scale(Size view) => Fit(view) * _zoom;

    private (Size View, Orrery Orrery, double Scale, double Shrink)? _fit;

    /// <summary>Distances are drawn this much closer when the system does not fit even with its orbits closest.</summary>
    private double Shrink => Math.Min(1, (_fit?.Shrink ?? 1) * _zoom);

    /// <summary>
    /// The scale at which the whole system fits the box. Planets are pushed out from crowded stars by a fixed number
    /// of pixels, so the fit is searched for rather than worked out from the orrery's size.
    /// </summary>
    private double Fit(Size view)
    {
        if (Orrery is not { Size: > 0 } o || view.Width <= 0 || view.Height <= 0) return 1;
        if (_fit is { } f && f.View == view && ReferenceEquals(f.Orrery, o)) return f.Scale;
        // How much bigger than the box the system is at this scale (1 or less: it fits).
        double Over(double scale)
        {
            ClearPlaces();
            var over = 0.0;
            foreach (var item in o.Bodies)
            {
                var (p, hidden) = Place(item, scale, default);
                if (hidden) continue;
                over = Math.Max(over, Math.Max((Math.Abs(p.X) + 45) / (view.Width / 2 - Edge),
                    (Math.Abs(p.Y) + item.Size / 2 + 16) / (view.Height / 2 - Edge)));
            }
            return over;
        }
        var hi = Math.Max(view.Width, view.Height) / o.Size;
        // The scale at which the orrery's own layout (made so nothing overlaps) fits the box. Going below it only
        // squeezes the orbits into the pushed-out minimum, and leaves the wheel nothing to zoom.
        var lo = Math.Min(hi, Math.Max(view.Width / 2, Math.Min(view.Width, view.Height)) / o.Size);
        var fit = hi;
        var shrink = 1.0;
        if (Over(hi) > 1)
        {
            if (Over(lo) > 1)
            {
                // Even with the orbits drawn closest the crowd does not fit: draw it closer still. Discs may touch.
                fit = lo;
                shrink = 1 / Over(lo);
            }
            else
            {
                for (var i = 0; i < 24; i++)
                {
                    var mid = Math.Sqrt(lo * hi);
                    if (Over(mid) <= 1) lo = mid; else hi = mid;
                }
                fit = lo;
            }
        }
        ClearPlaces();
        _fit = (view, o, fit, shrink);
        return fit;
    }

    private void ClearPlaces()
    {
        _placed.Clear();
        _distance.Clear();
        _reach.Clear();
    }

    /// <summary>Where each body is on screen this layout pass, and whether it is shown.</summary>
    private readonly Dictionary<OrreryItem, (Point At, bool Hidden)> _placed = [];

    private readonly Dictionary<OrreryItem, double> _distance = [];

    /// <summary>
    /// The orbit's radius on screen: to scale with the zoom, but a planet never sits on its star or on the planet
    /// inside it (it is pushed out). Moons are left to scale; they hide until there is room.
    /// </summary>
    private double Distance(OrreryItem item, double scale)
    {
        if (_distance.TryGetValue(item, out var known)) return known;
        var r = item.OrbitRadius * scale;
        if (!item.IsMoon)
        {
            r = Math.Max(r, (item.Parent?.Size ?? 0) / 2 + Reach(item, scale) + 6);
            if (item.Inside is { } inside) r = Math.Max(r, Distance(inside, scale) + Reach(inside, scale) + Reach(item, scale) + 4);
        }
        _distance[item] = r;
        return r;
    }

    private readonly Dictionary<OrreryItem, double> _reach = [];

    /// <summary>How far round a body what is shown of it reaches: its disc, and the planets or moons out beside it.</summary>
    private double Reach(OrreryItem item, double scale)
    {
        if (_reach.TryGetValue(item, out var known)) return known;
        var reach = item.Size / 2;
        foreach (var child in item.Children)
        {
            var d = Distance(child, scale);
            if (child.IsMoon && (d < child.MinDistance)) continue;
            reach = Math.Max(reach, d + Reach(child, scale));
        }
        _reach[item] = reach;
        return reach;
    }

    private (Point At, bool Hidden) Place(OrreryItem item, Size view)
    {
        var (p, hidden) = Place(item, Scale(view), default);
        return (new Point(view.Width / 2 + _pan.X + p.X * Shrink, view.Height / 2 + _pan.Y + p.Y * Shrink), hidden);
    }

    private (Point At, bool Hidden) Place(OrreryItem item, double s, Point centre)
    {
        if (_placed.TryGetValue(item, out var known)) return known;
        (Point, bool) result;
        if (item.Parent is not { } parent)
            result = (centre, false);
        else
        {
            var (p, hidden) = Place(parent, s, centre);
            var r = Distance(item, s);
            result = (new Point(p.X + r * Math.Cos(item.Angle), p.Y - r * Math.Sin(item.Angle)),
                hidden || item.IsMoon && (r < item.MinDistance || item.Inside is { } inside && r - Distance(inside, s) < (inside.Size + item.Size) / 2 + 2));
        }
        _placed[item] = result;
        return result;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(Size.Infinity);
        return new Size(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 400 : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Fit(finalSize);
        ClearPlaces();
        _orbits.Arrange(new Rect(finalSize));
        _ship.Arrange(new Rect(finalSize));
        foreach (var child in Children)
        {
            if (child.DataContext is not OrreryItem item) { child.Arrange(default); continue; }
            var (p, hidden) = Place(item, finalSize);
            child.Opacity = hidden ? 0 : 1;
            child.IsHitTestVisible = !hidden;
            var d = child.DesiredSize;
            child.Arrange(new Rect(p.X - d.Width / 2, p.Y - item.Size * 0.8, d.Width, d.Height));
        }
        return finalSize;
    }

    private void DrawOrbits(DrawingContext ctx)
    {
        if (Orrery is not { } o) return;
        var view = Bounds.Size;
        var s = Scale(view);
        var pen = new Pen(Stroke ?? Brushes.Gray, 1);
        var dashed = new Pen(Stroke ?? Brushes.Gray, 1, new DashStyle([3, 4], 0));
        foreach (var orbit in o.Orbits)
        {
            if (orbit.Parent is not { } parent || Place(orbit, view).Hidden) continue;
            var r = Distance(orbit, s) * Shrink;
            if (r < 2) continue;
            ctx.DrawEllipse(null, orbit.IsBarycentre ? dashed : pen, Place(parent, view).At, r, r);
        }
    }

    private sealed class OrbitLayer(OrreryPanel owner) : Control
    {
        public override void Render(DrawingContext context) => owner.DrawOrbits(context);
    }

    private static readonly IBrush ShipFill = new SolidColorBrush(Color.Parse("#7AA7FF"));
    private static readonly IPen ShipEdge = new Pen(new SolidColorBrush(Color.Parse("#0A0E13")), 1);
    private static readonly IBrush ShipGlow = new SolidColorBrush(Color.FromArgb(60, 0x7A, 0xA7, 0xFF));

    /// <summary>
    /// Your ship: a small blue ship up and to the left of the body it is at, pointing at it. (The journal tells which
    /// body you are at, not where in the system you are, so it waits beside the last one.)
    /// </summary>
    private void DrawShip(DrawingContext ctx)
    {
        if (Orrery?.Ship is not { } at) return;
        var (p, hidden) = Place(at, Bounds.Size);
        // A moon hidden behind its planet: show the ship by whatever is shown.
        for (var item = at; hidden && item.Parent is { } parent; item = parent) (p, hidden) = Place(parent, Bounds.Size);
        var d = at.Size / 2 + 16;
        var c = new Point(p.X - d * 0.72, p.Y - d * 0.72);
        // Pointing down and to the right, at the body.
        var dir = new Vector(0.7071, 0.7071);
        var side = new Vector(-dir.Y, dir.X);
        Point P(double f, double s) => c + dir * f + side * s;
        var g = new StreamGeometry();
        using (var sg = g.Open())
        {
            sg.BeginFigure(P(10, 0), true);
            sg.LineTo(P(-7, 7.5));
            sg.LineTo(P(-3.5, 0));
            sg.LineTo(P(-7, -7.5));
            sg.EndFigure(true);
        }
        ctx.DrawEllipse(ShipGlow, null, c, 12, 12);
        ctx.DrawGeometry(ShipFill, ShipEdge, g);
    }

    private sealed class ShipLayer(OrreryPanel owner) : Control
    {
        public override void Render(DrawingContext context) => owner.DrawShip(context);
    }

    /// <summary>
    /// The wheel zooms. Taken on the way in (tunnelling), so a page or list that scrolls around the orrery never
    /// gets it first.
    /// </summary>
    private static double Distance2(Point a, Point b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled) return;
        var view = Bounds.Size;
        // Keep the body nearest the pointer where it is: the drawing does not grow evenly (crowded planets are
        // pushed out), so the body is followed rather than worked out.
        var p = e.GetPosition(this);
        OrreryItem? anchor = null;
        Point before = default;
        if (Orrery is { } o)
        {
            ClearPlaces();
            foreach (var item in o.Bodies.Concat(o.Orbits))
            {
                var (at, hidden) = Place(item, view);
                if (hidden) continue;
                if (anchor is null || Distance2(at, p) < Distance2(before, p)) (anchor, before) = (item, at);
            }
        }
        _zoom = Math.Clamp(_zoom * Math.Pow(1.25, e.Delta.Y), 1, MaxZoom);
        ClearPlaces();
        if (_zoom <= 1) _pan = default;
        else if (anchor is not null)
        {
            var after = Place(anchor, view).At;
            _pan += before - after;
        }
        OnMoved();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.ClickCount == 2)
        {
            _zoom = 1;
            _pan = default;
            OnMoved();
            e.Handled = true;
            return;
        }
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragFrom = e.GetPosition(this);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from) return;
        var p = e.GetPosition(this);
        _pan += p - from;
        _dragFrom = p;
        OnMoved();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragFrom = null;
        e.Pointer.Capture(null);
    }
}
