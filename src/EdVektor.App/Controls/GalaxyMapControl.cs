using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Controls;

/// <summary>
/// The galaxy map: the painted galaxy with your travels, the route, landmarks and pins on top, seen from above with the
/// galactic centre up (as in the game). The wheel zooms round the pointer, dragging moves, a double-click zooms in, a
/// click picks the nearest place. Where it looks lives in a <see cref="GalaxyCamera"/>, so the page can keep it.
/// </summary>
public sealed class GalaxyMapControl : Control
{
    public static readonly StyledProperty<GalaxyScene?> SceneProperty = AvaloniaProperty.Register<GalaxyMapControl, GalaxyScene?>(nameof(Scene));
    public static readonly StyledProperty<GalaxyCamera?> CameraProperty = AvaloniaProperty.Register<GalaxyMapControl, GalaxyCamera?>(nameof(Camera));

    private const double PickReach = 11;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private Bitmap? _galaxy;
    private Point? _pressAt;
    private Point? _dragFrom;
    private bool _dragged;
    private Point? _pointer;
    private MapTarget? _hover;
    private CameraRequest? _pending;

    // A flight: from, to, started.
    private (double X, double Z, double S) _flyFrom, _flyTo;
    private DateTime _flyStart;
    private readonly DispatcherTimer _flyTimer;
    private const double FlySeconds = 0.55;

    static GalaxyMapControl()
    {
        AffectsRender<GalaxyMapControl>(SceneProperty);
        CameraProperty.Changed.AddClassHandler<GalaxyMapControl>((c, e) =>
        {
            if (e.OldValue is GalaxyCamera old) { old.Requested -= c.OnRequest; old.Moved -= c.InvalidateVisual; }
            if (e.NewValue is GalaxyCamera now) { now.Requested += c.OnRequest; now.Moved += c.InvalidateVisual; }
            c.InvalidateVisual();
        });
    }

    public GalaxyMapControl()
    {
        ClipToBounds = true;
        Focusable = true;
        // (The constructor that takes a callback would start it at once.)
        _flyTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        _flyTimer.Tick += (_, _) => FlyStep();
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        GalaxyBackdrop.Get().ContinueWith(t =>
        {
            _galaxy = t.Result;
            InvalidateVisual();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public GalaxyScene? Scene { get => GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    public GalaxyCamera? Camera { get => GetValue(CameraProperty); set => SetValue(CameraProperty, value); }

    /// <summary>A place was clicked (null: empty space).</summary>
    public event Action<MapTarget?>? Picked;

    // ---- Camera ------------------------------------------------------------------------------------------------

    private double Cx => Camera?.CenterX ?? 0;
    private double Cz => Camera?.CenterZ ?? 0;
    private double S => Camera?.Scale ?? 0.01;

    private Point ToScreen(double x, double z) =>
        new(Bounds.Width / 2 + (x - Cx) * S, Bounds.Height / 2 - (z - Cz) * S);

    private (double X, double Z) ToWorld(Point p) =>
        (Cx + (p.X - Bounds.Width / 2) / S, Cz - (p.Y - Bounds.Height / 2) / S);

    private void OnRequest(CameraRequest request)
    {
        if (Bounds.Width < 10 || Bounds.Height < 10)
        {
            _pending = request;
            return;
        }
        double x, z, s;
        if (request.IsPoint)
        {
            (x, z, s) = (request.MinX, request.MinZ, request.Scale ?? S);
        }
        else
        {
            const double margin = 70;
            x = (request.MinX + request.MaxX) / 2;
            z = (request.MinZ + request.MaxZ) / 2;
            var w = Math.Max(request.MaxX - request.MinX, 40);
            var h = Math.Max(request.MaxZ - request.MinZ, 40);
            s = Math.Min((Bounds.Width - 2 * margin) / w, (Bounds.Height - 2 * margin) / h);
            s = Math.Clamp(s, GalaxyCamera.MinScale, 3);
        }
        _flyFrom = (Cx, Cz, S);
        _flyTo = (x, z, Math.Clamp(s, GalaxyCamera.MinScale, GalaxyCamera.MaxScale));
        _flyStart = DateTime.UtcNow;
        _flyTimer.Start();
    }

    private void FlyStep()
    {
        var t = Math.Min(1, (DateTime.UtcNow - _flyStart).TotalSeconds / FlySeconds);
        var e = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        var s = Math.Exp(Math.Log(_flyFrom.S) + (Math.Log(_flyTo.S) - Math.Log(_flyFrom.S)) * e);
        Camera?.Set(_flyFrom.X + (_flyTo.X - _flyFrom.X) * e, _flyFrom.Z + (_flyTo.Z - _flyFrom.Z) * e, s);
        if (t >= 1) _flyTimer.Stop();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_pending is { } p && Bounds.Width >= 10 && Bounds.Height >= 10)
        {
            _pending = null;
            OnRequest(p);
            _flyStart = DateTime.UtcNow.AddSeconds(-FlySeconds); // the first view: no flight
            FlyStep();
        }
    }

    // ---- Input -------------------------------------------------------------------------------------------------

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (Camera is null) return;
        _flyTimer.Stop();
        var p = e.GetPosition(this);
        var (wx, wz) = ToWorld(p);
        var s = Math.Clamp(S * Math.Pow(1.25, e.Delta.Y), GalaxyCamera.MinScale, GalaxyCamera.MaxScale);
        // Keep the point under the pointer where it is.
        Camera.Set(wx - (p.X - Bounds.Width / 2) / s, wz + (p.Y - Bounds.Height / 2) / s, s);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var p = e.GetPosition(this);
        if (e.ClickCount == 2 && Camera is not null)
        {
            var (wx, wz) = ToWorld(p);
            Camera.FlyTo(wx, wz, Math.Min(S * 3, GalaxyCamera.MaxScale));
            e.Handled = true;
            return;
        }
        _flyTimer.Stop();
        _pressAt = _dragFrom = p;
        _dragged = false;
        e.Pointer.Capture(this);
        Focus();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        _pointer = p;
        if (_dragFrom is { } from && Camera is not null)
        {
            if (_pressAt is { } at && Math.Abs(p.X - at.X) + Math.Abs(p.Y - at.Y) > 4) _dragged = true;
            if (_dragged) Camera.Set(Cx - (p.X - from.X) / S, Cz + (p.Y - from.Y) / S, S);
            _dragFrom = p;
            return;
        }
        var hover = Nearest(p);
        if (!ReferenceEquals(hover, _hover)) _hover = hover;
        Cursor = hover is null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        _hover = null;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragFrom is not null && !_dragged) Picked?.Invoke(Nearest(e.GetPosition(this)));
        _dragFrom = _pressAt = null;
        e.Pointer.Capture(null);
    }

    /// <summary>The place nearest the pointer, within reach: you, marks, the route, then systems.</summary>
    private MapTarget? Nearest(Point p)
    {
        if (Scene is not { } scene) return null;
        MapTarget? best = null;
        var bestD = PickReach * PickReach;
        void Try(MapTarget t, double bonus = 0)
        {
            var s = ToScreen(t.X, t.Z);
            var d = (s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y) - bonus;
            if (d < bestD) (best, bestD) = (t, d);
        }
        if (scene.You is { } you) Try(you, 20);
        foreach (var m in scene.Marks) Try(m.Target, 10);
        foreach (var r in scene.Route) Try(r);
        foreach (var d in scene.Dots) Try(d.Target);
        return best;
    }

    // ---- Drawing -----------------------------------------------------------------------------------------------

    private IBrush Res(string key, IBrush fallback) => this.TryFindResource(key, out var v) && v is IBrush b ? b : fallback;
    private Color ResColor(string key, Color fallback) => this.TryFindResource(key, out var v) && v is Color c ? c : fallback;

    private FontFamily Font(string key) => this.TryFindResource(key, out var v) && v is FontFamily f ? f : FontFamily.Default;

    public override void Render(DrawingContext ctx)
    {
        var view = new Rect(Bounds.Size);
        ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(5, 8, 12)), view);
        if (Camera is null) return;
        var scene = Scene ?? GalaxyScene.Empty;

        DrawGalaxy(ctx, scene);
        DrawGrid(ctx, view, scene);
        DrawRegions(ctx, view, scene);
        DrawPath(ctx, view, scene);
        DrawDots(ctx, view, scene);
        DrawRoute(ctx, view, scene);
        var placed = new List<Rect>();
        DrawYou(ctx, scene, placed);
        DrawMarks(ctx, view, scene, placed);
        DrawSelected(ctx, scene, placed);
        DrawHover(ctx, view, scene);
        DrawScale(ctx, view);
    }

    private void DrawGalaxy(DrawingContext ctx, GalaxyScene scene)
    {
        if (_galaxy is null || scene.GalaxyOpacity <= 0) return;
        var w = GalaxyBackdrop.World;
        var a = ToScreen(w.Left, w.Bottom);
        var b = ToScreen(w.Right, w.Top);
        var dest = Box(a, b);
        // The picture holds about 65 ly a pixel: close in it is only a blur, so it fades to a hint of where the arms are.
        var fade = Math.Clamp((Math.Log(S) - Math.Log(0.03)) / (Math.Log(0.4) - Math.Log(0.03)), 0, 1);
        using (ctx.PushOpacity(scene.GalaxyOpacity * (1 - 0.6 * fade)))
            ctx.DrawImage(_galaxy, new Rect(_galaxy.Size), dest);
    }

    private void DrawGrid(DrawingContext ctx, Rect view, GalaxyScene scene)
    {
        // Light years: a step that is 90 to 450 pixels wide.
        double[] steps = [1, 5, 10, 50, 100, 500, 1000, 5000, 10000];
        var step = steps.FirstOrDefault(st => st * S >= 90, 10000);
        if (step * S < 900)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(22, 139, 234, 244)), 1);
            Lines(ctx, view, pen, step, 0, 0);
        }
        if (scene.SectorGrid && Galaxy.SectorSize * S >= 10)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(70, 199, 146, 255)), 1, new DashStyle([4, 4], 0));
            Lines(ctx, view, pen, Galaxy.SectorSize, Galaxy.SectorOriginX, Galaxy.SectorOriginZ);
        }
    }

    private void DrawRegions(DrawingContext ctx, Rect view, GalaxyScene scene)
    {
        if (scene.Regions is not { } regions) return;
        var keep = view.Inflate(4);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            foreach (var b in regions.Borders)
            {
                var a = ToScreen(b.X1, b.Z1);
                var e = ToScreen(b.X2, b.Z2);
                if (!keep.Intersects(Box(a, e).Inflate(1))) continue;
                c.BeginFigure(a, false);
                c.LineTo(e);
                c.EndFigure(false);
            }
        }
        var line = Color.FromArgb(90, 199, 146, 255);
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(line), 1), g);
        // Names in the middle of each region, sized to fit; small regions get theirs as the map zooms in.
        var text = new SolidColorBrush(Color.FromArgb(150, 214, 190, 255));
        foreach (var l in regions.Labels)
        {
            var room = l.Room * S;
            if (room < 34) continue;
            var p = ToScreen(l.X, l.Z);
            if (!view.Inflate(200).Contains(p)) continue;
            var size = Math.Clamp(room / 5, 10, 17);
            var ft = Text(l.Name.ToUpperInvariant(), size, text, mono: true);
            if (ft.Width > room * 2.6) continue;
            ctx.DrawText(ft, new Point(p.X - ft.Width / 2, p.Y - ft.Height / 2));
        }
    }

    private void Lines(DrawingContext ctx, Rect view, IPen pen, double step, double originX, double originZ)
    {
        var (x0, z1) = ToWorld(view.TopLeft);
        var (x1, z0) = ToWorld(view.BottomRight);
        for (var x = originX + Math.Floor((x0 - originX) / step) * step; x <= x1; x += step)
        {
            var sx = Math.Round(ToScreen(x, 0).X) + 0.5;
            ctx.DrawLine(pen, new Point(sx, 0), new Point(sx, view.Height));
        }
        for (var z = originZ + Math.Floor((z0 - originZ) / step) * step; z <= z1; z += step)
        {
            var sy = Math.Round(ToScreen(0, z).Y) + 0.5;
            ctx.DrawLine(pen, new Point(0, sy), new Point(view.Width, sy));
        }
    }

    private void DrawPath(DrawingContext ctx, Rect view, GalaxyScene scene)
    {
        if (scene.Segments.Count == 0) return;
        var keep = view.Inflate(40);
        // Polylines per colour and line style; points closer than a pixel and a half are merged.
        var lines = new Dictionary<(int Color, bool Dashed), List<List<Point>>>();
        foreach (var seg in scene.Segments)
        {
            var a = ToScreen(seg.X1, seg.Z1);
            var b = ToScreen(seg.X2, seg.Z2);
            if (!keep.Intersects(Box(a, b).Inflate(1))) continue;
            var key = (seg.Color, seg.Dashed);
            if (!lines.TryGetValue(key, out var figures)) lines[key] = figures = [];
            if (figures.Count > 0 && figures[^1] is var line && Close(line[^1], a, 0.01))
            {
                if (!Close(line[^1], b, 1.5)) line.Add(b);
                continue;
            }
            figures.Add([a, b]);
        }
        foreach (var ((color, dashed), figures) in lines.OrderBy(k => k.Key.Color))
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                foreach (var line in figures)
                {
                    c.BeginFigure(line[0], false);
                    for (var i = 1; i < line.Count; i++) c.LineTo(line[i]);
                    c.EndFigure(false);
                }
            }
            var col = color < scene.Palette.Count ? scene.Palette[color] : Colors.White;
            var pen = new Pen(new SolidColorBrush(col), dashed ? 1.2 : 1.6, dashed ? new DashStyle([3, 3], 0) : null,
                PenLineCap.Round, PenLineJoin.Round);
            ctx.DrawGeometry(null, pen, g);
        }
    }

    private static Rect Box(Point a, Point b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private static bool Close(Point a, Point b, double d) => Math.Abs(a.X - b.X) < d && Math.Abs(a.Y - b.Y) < d;

    private void DrawDots(DrawingContext ctx, Rect view, GalaxyScene scene)
    {
        if (scene.Dots.Count == 0) return;
        // Far out the dots would only blot out the path; they come in as the map zooms.
        var size = S < 0.05 ? 2.0 : S < 0.5 ? 3.0 : 5.0;
        var seen = new HashSet<long>();
        var brushes = scene.Palette.Select(c => (IBrush)new SolidColorBrush(c)).ToArray();
        foreach (var dot in scene.Dots)
        {
            var p = ToScreen(dot.Target.X, dot.Target.Z);
            if (!view.Contains(p)) continue;
            var cell = ((long)(p.X / size) << 32) | (uint)(int)(p.Y / size);
            if (!seen.Add(cell)) continue;
            var brush = dot.Color < brushes.Length ? brushes[dot.Color] : Brushes.White;
            ctx.FillRectangle(brush, new Rect(p.X - size / 2, p.Y - size / 2, size, size));
        }
    }

    private void DrawRoute(DrawingContext ctx, Rect view, GalaxyScene scene)
    {
        if (scene.Route.Count < 2) return;
        var accent = ResColor("AccentColor", Color.Parse("#3DD9EB"));
        var flownPen = new Pen(new SolidColorBrush(accent, 0.35), 2, null, PenLineCap.Round, PenLineJoin.Round);
        var aheadPen = new Pen(new SolidColorBrush(accent), 2.4, null, PenLineCap.Round, PenLineJoin.Round);
        var here = Math.Clamp(scene.RouteIndex, 0, scene.Route.Count - 1);
        void Line(int from, int to, IPen pen)
        {
            if (to - from < 1) return;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(ToScreen(scene.Route[from].X, scene.Route[from].Z), false);
                var lastP = ToScreen(scene.Route[from].X, scene.Route[from].Z);
                for (var i = from + 1; i <= to; i++)
                {
                    var p = ToScreen(scene.Route[i].X, scene.Route[i].Z);
                    if (i < to && Close(lastP, p, 1.5)) continue;
                    c.LineTo(p);
                    lastP = p;
                }
                c.EndFigure(false);
            }
            ctx.DrawGeometry(null, pen, g);
        }
        Line(0, here, flownPen);
        Line(here, scene.Route.Count - 1, aheadPen);

        // Stops, when they are far enough apart to tell.
        var first = ToScreen(scene.Route[0].X, scene.Route[0].Z);
        var lastStop = ToScreen(scene.Route[^1].X, scene.Route[^1].Z);
        var spacing = Math.Sqrt(Dist2(first, lastStop)) / scene.Route.Count;
        if (spacing > 7)
        {
            var fill = new SolidColorBrush(Color.FromRgb(5, 8, 12));
            for (var i = 0; i < scene.Route.Count; i++)
            {
                var p = ToScreen(scene.Route[i].X, scene.Route[i].Z);
                if (!view.Inflate(10).Contains(p)) continue;
                ctx.DrawEllipse(fill, i < here ? flownPen : aheadPen, p, 2.6, 2.6);
            }
        }
        // The next stop.
        if (here + 1 < scene.Route.Count)
        {
            var next = ToScreen(scene.Route[here + 1].X, scene.Route[here + 1].Z);
            ctx.DrawEllipse(new SolidColorBrush(accent), null, next, 3.5, 3.5);
        }
    }

    private void DrawYou(DrawingContext ctx, GalaxyScene scene, List<Rect> placed)
    {
        if (scene.You is not { } you) return;
        var p = ToScreen(you.X, you.Z);
        var accent = ResColor("AccentColor", Color.Parse("#3DD9EB"));
        var pen = new Pen(new SolidColorBrush(accent), 2);
        ctx.DrawEllipse(new SolidColorBrush(accent, 0.18), null, p, 16, 16);
        ctx.DrawEllipse(null, pen, p, 8, 8);
        ctx.DrawEllipse(new SolidColorBrush(accent), null, p, 3, 3);
        // Crosshair ticks, the app's target frame.
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            ctx.DrawLine(pen, new Point(p.X + dx * 11, p.Y + dy * 11), new Point(p.X + dx * 17, p.Y + dy * 17));
        Label(ctx, placed, p, 20, "YOU · " + you.Name, new SolidColorBrush(accent), bold: true, force: true);
    }

    private void DrawMarks(DrawingContext ctx, Rect view, GalaxyScene scene, List<Rect> placed)
    {
        var landmark = Res("SpaceTextBrush", Brushes.White);
        var gold = Res("GoldBrush", Brushes.Gold);
        var accent = Res("AccentSoftBrush", Brushes.Cyan);
        var poi = Res("InfoBrush", Brushes.CornflowerBlue);
        var dark = new SolidColorBrush(Color.FromRgb(5, 8, 12));
        var poiCells = new HashSet<long>();
        // Pins and the destination first, so their names win a crowded spot; then landmarks, then GEC points.
        foreach (var m in scene.Marks.OrderBy(m => m.Kind switch { MapMarkKind.Landmark => 1, MapMarkKind.Poi => 2, _ => 0 }))
        {
            var p = ToScreen(m.Target.X, m.Target.Z);
            if (!view.Inflate(60).Contains(p)) continue;
            if (m.Kind == MapMarkKind.Poi)
            {
                // Hundreds of them: one marker per few pixels, names only once the map is close enough to read them.
                var cell = ((long)Math.Floor(p.X / 5) << 32) | (uint)(int)Math.Floor(p.Y / 5);
                if (!poiCells.Add(cell)) continue;
                ctx.DrawEllipse(dark, new Pen(poi, 1.4), p, 3.6, 3.6);
                ctx.DrawEllipse(poi, null, p, 1.3, 1.3);
                if (S >= 0.05) Label(ctx, placed, p, 8, m.Label, poi);
                continue;
            }
            var brush = m.Kind switch { MapMarkKind.Pin => gold, MapMarkKind.Destination => accent, _ => landmark };
            var pen = new Pen(brush, 1.5);
            switch (m.Kind)
            {
                case MapMarkKind.Landmark:
                    var d = new StreamGeometry();
                    using (var c = d.Open())
                    {
                        c.BeginFigure(new Point(p.X, p.Y - 5), true);
                        c.LineTo(new Point(p.X + 5, p.Y));
                        c.LineTo(new Point(p.X, p.Y + 5));
                        c.LineTo(new Point(p.X - 5, p.Y));
                        c.EndFigure(true);
                    }
                    ctx.DrawGeometry(dark, pen, d);
                    break;
                case MapMarkKind.Pin:
                    ctx.DrawLine(pen, p, new Point(p.X, p.Y - 12));
                    ctx.DrawEllipse(brush, null, new Point(p.X, p.Y - 14), 4, 4);
                    ctx.DrawEllipse(brush, null, p, 1.6, 1.6);
                    break;
                default: // Destination: a flag
                    ctx.DrawLine(pen, p, new Point(p.X, p.Y - 16));
                    var f = new StreamGeometry();
                    using (var c = f.Open())
                    {
                        c.BeginFigure(new Point(p.X, p.Y - 16), true);
                        c.LineTo(new Point(p.X + 10, p.Y - 12.5));
                        c.LineTo(new Point(p.X, p.Y - 9));
                        c.EndFigure(true);
                    }
                    ctx.DrawGeometry(brush, null, f);
                    break;
            }
            Label(ctx, placed, p, m.Kind == MapMarkKind.Landmark ? 9 : 12, m.Label, brush, bold: m.Kind != MapMarkKind.Landmark);
        }
    }

    private void DrawSelected(DrawingContext ctx, GalaxyScene scene, List<Rect> placed)
    {
        if (scene.Selected is not { } sel) return;
        var p = ToScreen(sel.X, sel.Z);
        var pen = new Pen(Res("SpaceTextBrush", Brushes.White), 1.5);
        // Corner brackets, like a target lock.
        const double r = 10, l = 4;
        foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
        {
            var corner = new Point(p.X + sx * r, p.Y + sy * r);
            ctx.DrawLine(pen, corner, new Point(corner.X - sx * l, corner.Y));
            ctx.DrawLine(pen, corner, new Point(corner.X, corner.Y - sy * l));
        }
        // A pin, landmark or you already carry the name.
        var named = scene.You?.Name == sel.Name || scene.Marks.Any(m => m.Target.Name == sel.Name);
        if (!named) Label(ctx, placed, p, 14, sel.Name, Res("SpaceTextBrush", Brushes.White), bold: true, force: true);
    }

    private void DrawHover(DrawingContext ctx, Rect view, GalaxyScene scene)
    {
        if (_pointer is not { } at || _dragFrom is not null) return;
        // Where the pointer is, in the corner.
        var (wx, wz) = ToWorld(at);
        var coords = $"X {wx.ToString("#,0", Inv)}  Z {wz.ToString("#,0", Inv)}  ·  {Math.Sqrt(wx * wx + wz * wz).ToString("#,0", Inv)} ly from Sol";
        var ft = Text(coords, 11, Res("SpaceDimBrush", Brushes.Gray), mono: true);
        ctx.DrawText(ft, new Point(view.Width - ft.Width - 12, view.Height - ft.Height - 10));

        if (_hover is not { } h || ReferenceEquals(h, scene.Selected)) return;
        var p = ToScreen(h.X, h.Z);
        ctx.DrawEllipse(null, new Pen(Res("SpaceTextBrush", Brushes.White), 1), p, 6, 6);
        var name = Text(h.Name, 12, Res("SpaceTextBrush", Brushes.White), bold: true);
        var box = new Rect(p.X + 12, p.Y - name.Height - 10, name.Width + 12, name.Height + 6);
        if (box.Right > view.Width) box = box.WithX(p.X - box.Width - 12);
        if (box.Top < 0) box = box.WithY(p.Y + 10);
        ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(225, 14, 20, 27)), box);
        ctx.DrawRectangle(new Pen(Res("SpaceLineBrush", Brushes.Gray), 1), box);
        ctx.DrawText(name, new Point(box.X + 6, box.Y + 3));
    }

    private void DrawScale(DrawingContext ctx, Rect view)
    {
        // A bar 60 to 160 pixels long, in round light years.
        double[] nice = [1, 2, 5];
        var ly = 1.0;
        for (var mag = 1.0; mag < 1e6; mag *= 10)
        {
            var hit = nice.Select(n => n * mag).FirstOrDefault(n => n * S >= 60);
            if (hit > 0) { ly = hit; break; }
        }
        var len = ly * S;
        var y = view.Height - 16;
        const double x = 14;
        var pen = new Pen(Res("SpaceDimBrush", Brushes.Gray), 1.5);
        ctx.DrawLine(pen, new Point(x, y), new Point(x + len, y));
        ctx.DrawLine(pen, new Point(x, y - 4), new Point(x, y + 1));
        ctx.DrawLine(pen, new Point(x + len, y - 4), new Point(x + len, y + 1));
        var label = Text(ly.ToString("#,0", Inv) + " ly", 11, Res("SpaceDimBrush", Brushes.Gray), mono: true);
        ctx.DrawText(label, new Point(x + len + 8, y - label.Height / 2 - 1));
        var up = Text("▲ Galactic centre", 11, Res("SpaceDimBrush", Brushes.Gray), mono: true);
        ctx.DrawText(up, new Point(x + len + label.Width + 24, y - up.Height / 2 - 1));
    }

    private void Label(DrawingContext ctx, List<Rect> placed, Point p, double dx, string text, IBrush brush, bool bold = false, bool force = false)
    {
        var ft = Text(text, bold ? 12 : 11, brush, bold: bold);
        // Right of the mark, else left, else above or below; never on top of another name.
        Point[] spots =
        [
            new(p.X + dx, p.Y - ft.Height / 2),
            new(p.X - dx - ft.Width, p.Y - ft.Height / 2),
            new(p.X - ft.Width / 2, p.Y - dx - ft.Height),
            new(p.X - ft.Width / 2, p.Y + dx),
        ];
        for (var i = 0; i < spots.Length; i++)
        {
            var spot = spots[i];
            var r = new Rect(spot, new Size(ft.Width, ft.Height)).Inflate(2);
            // A name that must show takes the first free spot, or the last one tried when none is free.
            if (placed.Any(o => o.Intersects(r)) && !(force && i == spots.Length - 1)) continue;
            placed.Add(r);
            // A dark halo keeps names readable over the bright core.
            ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(150, 5, 8, 12)), r);
            ctx.DrawText(ft, spot);
            return;
        }
    }

    private FormattedText Text(string text, double size, IBrush brush, bool bold = false, bool mono = false) =>
        new(text, Inv, FlowDirection.LeftToRight,
            new Typeface(Font(mono ? "MonoFont" : "UiFont"), FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal),
            size, brush);

    private static double Dist2(Point a, Point b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
}
