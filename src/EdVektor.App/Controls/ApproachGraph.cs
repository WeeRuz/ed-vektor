using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace EdVektor.App.Controls;

/// <summary>
/// What the approach graph draws, in metres: the ship at <see cref="Altitude"/>, the path it is on
/// (<see cref="ShipAngle"/> degrees below the horizon, null while still measuring), the safe path
/// (<see cref="SafePath"/>, points ahead/up from the ship), and in orbital cruise and the glide the safe band of
/// angles (<see cref="BandMin"/>–<see cref="BandMax"/>).
/// </summary>
public sealed record ApproachPicture(double Altitude, double? ShipAngle, IReadOnlyList<(double X, double H)> SafePath,
    double? BandMin = null, double? BandMax = null);

/// <summary>
/// The Approach overlay's side view (after WeeRuz's sketch, 2026-12-05): the ship as an orange triangle on the left,
/// the ground at the bottom, your own path as an orange line and the safe path as a green one. Both axes have the
/// same scale, so the angles you see are the real ones.
/// </summary>
public sealed class ApproachGraph : Control
{
    public static readonly StyledProperty<ApproachPicture?> PictureProperty =
        AvaloniaProperty.Register<ApproachGraph, ApproachPicture?>(nameof(Picture));

    static ApproachGraph() => AffectsRender<ApproachGraph>(PictureProperty);

    public ApproachPicture? Picture { get => GetValue(PictureProperty); set => SetValue(PictureProperty, value); }

    private IBrush Res(string key, string fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush b ? b : new SolidColorBrush(Color.Parse(fallback));

    private static IBrush Fade(IBrush b, byte alpha) =>
        b is ISolidColorBrush s ? new SolidColorBrush(Color.FromArgb(alpha, s.Color.R, s.Color.G, s.Color.B)) : b;

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 40 || h < 20 || Picture is not { Altitude: > 0 } p) return;

        var orange = Res("EliteOrangeBrush", "#FF8A1F");
        var good = Res("GoodBrush", "#5FD38D");
        var dim = Res("DimBrush", "#8A9BAD");

        // Same scale both ways: the ship sits 12 % from the top and 4 % from the left, the ground 6 px from the bottom.
        const double left = 10, ground = 6;
        var top = h * 0.12;
        var scale = (h - ground - top) / p.Altitude;
        var shipAt = new Point(left, top);
        Point At(double x, double up) => new(left + x * scale, h - ground - up * scale);

        using var clip = ctx.PushClip(new Rect(0, 0, w, h));

        // The ground.
        ctx.DrawLine(new Pen(Fade(dim, 110), 1), new Point(0, h - ground), new Point(w, h - ground));

        // The safe band of angles (orbital cruise and glide), a faint green wedge.
        if (p.BandMin is { } bMin && p.BandMax is { } bMax)
        {
            var reach = w * 2;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(shipAt, true);
                c.LineTo(Ray(shipAt, bMin, reach));
                c.LineTo(Ray(shipAt, bMax, reach));
                c.EndFigure(true);
            }
            ctx.DrawGeometry(Fade(good, 26), null, g);
        }

        // The safe path.
        if (p.SafePath.Count > 1)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(At(p.SafePath[0].X, p.SafePath[0].H), false);
                foreach (var (x, up) in p.SafePath.Skip(1)) c.LineTo(At(x, up));
                c.EndFigure(false);
            }
            ctx.DrawGeometry(null, new Pen(good, 1.6), g);
        }

        // Your path, straight on as you fly now.
        if (p.ShipAngle is { } angle)
            ctx.DrawLine(new Pen(orange, 1.6), shipAt, Ray(shipAt, angle, w * 2));

        // The ship.
        var tri = new StreamGeometry();
        using (var c = tri.Open())
        {
            c.BeginFigure(new Point(shipAt.X, shipAt.Y - 6), true);
            c.LineTo(new Point(shipAt.X + 6, shipAt.Y + 4));
            c.LineTo(new Point(shipAt.X - 6, shipAt.Y + 4));
            c.EndFigure(true);
        }
        ctx.DrawGeometry(orange, null, tri);
    }

    /// <summary>A point <paramref name="length"/> px from <paramref name="from"/>, <paramref name="degrees"/> below the horizon.</summary>
    private static Point Ray(Point from, double degrees, double length)
    {
        var r = degrees * Math.PI / 180;
        return new Point(from.X + Math.Cos(r) * length, from.Y + Math.Sin(r) * length);
    }
}
