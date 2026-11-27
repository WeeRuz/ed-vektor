using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace EdVektor.App.Controls;

public enum MiningRadarKind { Deposit, Ship, Landing }

/// <summary>A mark on the mining radar: metres to your right and ahead of you, how far and which compass bearing.</summary>
public sealed record MiningRadarMark(MiningRadarKind Kind, double Right, double Ahead, double DistanceM, double Bearing, string Tag, string Label);

/// <summary>
/// The surface mining radar (Economy › Mining › Surface): you in the middle facing up, the deposits the Rhino refined
/// at (diamonds), your ship and where it landed last time. Zooms to fit the farthest mark, with round ring steps.
/// </summary>
public sealed class MiningRadar : Control
{
    public static readonly StyledProperty<IReadOnlyList<MiningRadarMark>?> MarksProperty =
        AvaloniaProperty.Register<MiningRadar, IReadOnlyList<MiningRadarMark>?>(nameof(Marks));

    static MiningRadar() => AffectsRender<MiningRadar>(MarksProperty);

    public IReadOnlyList<MiningRadarMark>? Marks { get => GetValue(MarksProperty); set => SetValue(MarksProperty, value); }

    private static readonly double[] Steps = [50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000, 25_000, 50_000, 100_000, 250_000];

    /// <summary>A round ring spacing that puts at most four rings inside <paramref name="maxM"/> metres.</summary>
    public static double RingStep(double maxM) => Steps.FirstOrDefault(s => maxM / s <= 4, 500_000);

    public static string DistanceText(double m) =>
        m < 1_000 ? m.ToString("0", CultureInfo.InvariantCulture) + " m"
        : m < 10_000 ? (m / 1_000).ToString("0.0", CultureInfo.InvariantCulture) + " km"
        : (m / 1_000).ToString("#,0", CultureInfo.InvariantCulture) + " km";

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
        var marks = Marks ?? [];
        var far = marks.Count == 0 ? 0 : marks.Max(m => m.DistanceM);
        var maxM = Math.Max(250, far * 1.15);
        var scale = r / maxM;

        var field = Res("FieldBrush", "#0E141B");
        var line = Res("SeparatorBrush", "#1E2A36");
        var dim = Res("DimBrush", "#8A9BAD");
        var accent = Res("AccentBrush", "#3DD9EB");
        var gold = Res("GoldBrush", "#F2C14E");
        var text = Res("TextBrush", "#E6EEF5");
        var mono = new Typeface(this.TryFindResource("MonoFont", ActualThemeVariant, out var f) && f is FontFamily ff ? ff : FontFamily.Default);

        ctx.DrawEllipse(field, new Pen(line, 1), c, r, r);
        var step = RingStep(maxM);
        var ringPen = new Pen(Fade(dim, 60), 1, new DashStyle([3, 4], 0));
        for (var ring = step; ring < maxM - 0.01; ring += step)
            ctx.DrawEllipse(null, ringPen, c, ring * scale, ring * scale);
        var crossPen = new Pen(Fade(dim, 40), 1);
        ctx.DrawLine(crossPen, new Point(c.X - r, c.Y), new Point(c.X + r, c.Y));
        ctx.DrawLine(crossPen, new Point(c.X, c.Y - r), new Point(c.X, c.Y + r));

        foreach (var m in marks)
        {
            var at = new Point(c.X + m.Right * scale, c.Y - m.Ahead * scale);
            switch (m.Kind)
            {
                case MiningRadarKind.Deposit:
                    var d = new StreamGeometry();
                    using (var g = d.Open())
                    {
                        g.BeginFigure(new Point(at.X, at.Y - 7), true);
                        g.LineTo(new Point(at.X + 6, at.Y));
                        g.LineTo(new Point(at.X, at.Y + 7));
                        g.LineTo(new Point(at.X - 6, at.Y));
                        g.EndFigure(true);
                    }
                    ctx.DrawGeometry(gold, null, d);
                    break;
                case MiningRadarKind.Ship:
                    ctx.DrawEllipse(accent, null, at, 6, 6);
                    break;
                default:
                    ctx.DrawEllipse(null, new Pen(dim, 1.5), at, 5, 5);
                    break;
            }
            if (m.Tag.Length > 0)
                ctx.DrawText(new FormattedText(m.Tag, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, mono, 11, text), new Point(at.X + 9, at.Y - 16));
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
        ctx.DrawGeometry(text, null, you);
        var legend = new FormattedText($"{DistanceText(maxM)} · rings every {DistanceText(step)}", CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, mono, 11, dim);
        ctx.DrawText(legend, new Point(c.X - legend.Width / 2, c.Y + r - 18));
    }
}
