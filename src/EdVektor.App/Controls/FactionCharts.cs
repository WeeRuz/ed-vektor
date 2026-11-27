using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace EdVektor.App.Controls;

/// <summary>
/// A thin meter: a track with a filled part. <see cref="Value"/> is 0–1 from the left, or with <see cref="Centered"/>
/// −1–1 from the middle (reputation: hostile to the left, allied to the right).
/// </summary>
public sealed class Meter : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<Meter, double>(nameof(Value));
    public static readonly StyledProperty<bool> CenteredProperty = AvaloniaProperty.Register<Meter, bool>(nameof(Centered));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<Meter, IBrush?>(nameof(Fill));

    static Meter() => AffectsRender<Meter>(ValueProperty, CenteredProperty, FillProperty);

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public bool Centered { get => GetValue(CenteredProperty); set => SetValue(CenteredProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 2 || h < 1) return;
        var track = Chart.Res(this, "CardHiBrush", "#1A2430");
        var fill = Fill ?? Chart.Res(this, "AccentBrush", "#3DD9EB");
        ctx.FillRectangle(track, new Rect(0, 0, w, h));
        if (Centered)
        {
            var v = Math.Clamp(Value, -1, 1);
            var mid = w / 2;
            var len = Math.Abs(v) * mid;
            ctx.FillRectangle(fill, v >= 0 ? new Rect(mid, 0, len, h) : new Rect(mid - len, 0, len, h));
            ctx.FillRectangle(Chart.Res(this, "DimBrush", "#8A9BAD"), new Rect(mid - 0.5, -1, 1, h + 2));
        }
        else
        {
            ctx.FillRectangle(fill, new Rect(0, 0, Math.Clamp(Value, 0, 1) * w, h));
        }
    }
}

/// <summary>One bar of <see cref="BarChart"/>: its value and the label under it (empty: no label).</summary>
public sealed record ChartBar(double Value, string Label);

/// <summary>Simple vertical bars (Powerplay merits per day), with the top value written at the side.</summary>
public sealed class BarChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<ChartBar>?> BarsProperty =
        AvaloniaProperty.Register<BarChart, IReadOnlyList<ChartBar>?>(nameof(Bars));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<BarChart, IBrush?>(nameof(Fill));

    static BarChart() => AffectsRender<BarChart>(BarsProperty, FillProperty);

    public IReadOnlyList<ChartBar>? Bars { get => GetValue(BarsProperty); set => SetValue(BarsProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var bars = Bars;
        if (bars is null || bars.Count == 0 || Bounds.Width < 40 || Bounds.Height < 40) return;
        var dim = Chart.Res(this, "DimBrush", "#8A9BAD");
        var line = Chart.Res(this, "SeparatorBrush", "#1E2A36");
        var fill = Fill ?? Chart.Res(this, "AccentBrush", "#3DD9EB");
        var font = new Typeface(Chart.Font(this, "MonoFont"));
        const double labelH = 18;
        const double axisW = 48;
        var plot = new Rect(axisW, 6, Bounds.Width - axisW, Bounds.Height - labelH - 6);
        var max = Math.Max(1, bars.Max(b => b.Value));

        ctx.DrawLine(new Pen(line, 1), plot.BottomLeft, plot.BottomRight);
        ctx.DrawLine(new Pen(line, 1, new DashStyle([2, 4], 0)), plot.TopLeft, plot.TopRight);
        Text(ctx, Short(max), font, dim, new Point(axisW - 6, plot.Top), right: true, middle: true);
        Text(ctx, "0", font, dim, new Point(axisW - 6, plot.Bottom), right: true, middle: true);

        var slot = plot.Width / bars.Count;
        var width = Math.Max(1, slot * 0.7);
        for (var i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            var x = plot.Left + i * slot + (slot - width) / 2;
            if (b.Value > 0)
            {
                var hgt = Math.Max(2, b.Value / max * plot.Height);
                ctx.FillRectangle(fill, new Rect(x, plot.Bottom - hgt, width, hgt));
            }
            if (b.Label.Length > 0)
                Text(ctx, b.Label, font, dim, new Point(x + width / 2, plot.Bottom + 3), centre: true);
        }
    }

    private static void Text(DrawingContext ctx, string s, Typeface font, IBrush brush, Point at,
        bool right = false, bool centre = false, bool middle = false)
    {
        var t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, font, 10, brush);
        var x = right ? at.X - t.Width : centre ? at.X - t.Width / 2 : at.X;
        var y = middle ? at.Y - t.Height / 2 : at.Y;
        ctx.DrawText(t, new Point(x, y));
    }

    private static string Short(double v) => v >= 1e6 ? (v / 1e6).ToString("0.#", CultureInfo.InvariantCulture) + "M"
        : v >= 1e4 ? (v / 1e3).ToString("0", CultureInfo.InvariantCulture) + "k"
        : v.ToString("#,0", CultureInfo.InvariantCulture);
}

internal static class Chart
{
    public static IBrush Res(Control c, string key, string fallback) =>
        c.TryFindResource(key, c.ActualThemeVariant, out var v) && v is IBrush b ? b : new SolidColorBrush(Color.Parse(fallback));

    public static FontFamily Font(Control c, string key) =>
        c.TryFindResource(key, c.ActualThemeVariant, out var v) && v is FontFamily f ? f : FontFamily.Default;
}
