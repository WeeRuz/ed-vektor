using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace EdVektor.App.Controls;

/// <summary>An earlier sample on the radar: metres to your right and ahead of you, and whether you are too close to it.</summary>
public sealed record RadarMark(int Number, double Right, double Ahead, bool TooClose);

/// <summary>
/// The sampling radar: you in the middle facing up, the earlier samples of the plant around you, each with its colony
/// range drawn round it (red while you are inside it, green once you are far enough), and a ring for every colony
/// range from you. A fixed zoom: the edge is <see cref="Reach"/> colony ranges away; a sample further out sits on the
/// edge in its direction.
/// </summary>
public sealed class SampleRadar : Control
{
    public const double Reach = 2.0;

    public static readonly StyledProperty<IReadOnlyList<RadarMark>?> MarksProperty =
        AvaloniaProperty.Register<SampleRadar, IReadOnlyList<RadarMark>?>(nameof(Marks));

    public static readonly StyledProperty<double> RangeProperty = AvaloniaProperty.Register<SampleRadar, double>(nameof(Range), 100);

    static SampleRadar() => AffectsRender<SampleRadar>(MarksProperty, RangeProperty);

    public IReadOnlyList<RadarMark>? Marks { get => GetValue(MarksProperty); set => SetValue(MarksProperty, value); }

    /// <summary>The colony range in metres.</summary>
    public double Range { get => GetValue(RangeProperty); set => SetValue(RangeProperty, value); }

    private IBrush Res(string key, string fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush b ? b : new SolidColorBrush(Color.Parse(fallback));

    private static IBrush Fade(IBrush b, byte alpha) =>
        b is ISolidColorBrush s ? new SolidColorBrush(Color.FromArgb(alpha, s.Color.R, s.Color.G, s.Color.B)) : b;

    public override void Render(DrawingContext ctx)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 40) return;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var r = size / 2 - 10;
        var range = Range > 0 ? Range : 100;
        var scale = r / (range * Reach);

        var field = Res("FieldBrush", "#0E141B");
        var line = Res("SeparatorBrush", "#1E2A36");
        var dim = Res("DimBrush", "#8A9BAD");
        var good = Res("GoodBrush", "#5FD38D");
        var bad = Res("BadBrush", "#FF6B6B");
        var accent = Res("AccentBrush", "#3DD9EB");
        var text = Res("TextBrush", "#E6EEF5");

        ctx.DrawEllipse(field, new Pen(line, 1), c, r, r);
        // A ring for every colony range, and the cross of ahead/right.
        var ringPen = new Pen(Fade(dim, 60), 1, new DashStyle([3, 4], 0));
        for (var ring = range; ring < range * Reach - 0.01; ring += range)
            ctx.DrawEllipse(null, ringPen, c, ring * scale, ring * scale);
        var crossPen = new Pen(Fade(dim, 40), 1);
        ctx.DrawLine(crossPen, new Point(c.X - r, c.Y), new Point(c.X + r, c.Y));
        ctx.DrawLine(crossPen, new Point(c.X, c.Y - r), new Point(c.X, c.Y + r));

        var mono = new Typeface(this.TryFindResource("MonoFont", ActualThemeVariant, out var f) && f is FontFamily ff ? ff : FontFamily.Default);
        foreach (var m in Marks ?? [])
        {
            var colour = m.TooClose ? bad : good;
            var at = new Point(c.X + m.Right * scale, c.Y - m.Ahead * scale);
            var v = at - c;
            var len = Math.Sqrt(v.X * v.X + v.Y * v.Y);
            // The colony range round the sample, clipped to the radar.
            using (ctx.PushGeometryClip(new EllipseGeometry(new Rect(c.X - r, c.Y - r, 2 * r, 2 * r))))
                ctx.DrawEllipse(Fade(colour, 28), new Pen(Fade(colour, 170), 1.2), at, range * scale, range * scale);
            var dot = len > r - 6 ? c + v * ((r - 6) / len) : at;
            ctx.DrawEllipse(colour, null, dot, 5, 5);
            var label = new FormattedText("#" + m.Number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, mono, 11, text);
            ctx.DrawText(label, new Point(dot.X + 7, dot.Y - 16));
        }

        // You, facing up.
        var you = new StreamGeometry();
        using (var g = you.Open())
        {
            g.BeginFigure(new Point(c.X, c.Y - 10), true);
            g.LineTo(new Point(c.X + 7, c.Y + 8));
            g.LineTo(new Point(c.X, c.Y + 4));
            g.LineTo(new Point(c.X - 7, c.Y + 8));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(accent, null, you);

        var edge = new FormattedText((range * Reach).ToString("#,0", CultureInfo.InvariantCulture) + " m", CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, mono, 11, dim);
        ctx.DrawText(edge, new Point(c.X + 4, c.Y - r + 2));
        var inner = new FormattedText(range.ToString("#,0", CultureInfo.InvariantCulture) + " m", CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, mono, 11, dim);
        ctx.DrawText(inner, new Point(c.X + 4, c.Y - range * scale + 2));
    }
}
