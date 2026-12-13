using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace EdVektor.App.Controls;

/// <summary>
/// One row of equal small items. As many whole items as fit are shown; when more are given than fit, the shown ones are
/// spread so the first sits at the left edge and the last at the right edge (the same distance to the edge on both
/// sides). When fewer are given than fit, they are spread over the whole width in the same way. A single item sits first,
/// alone. <see cref="SpreadLines"/> (placed behind it in the same cell) draws the thin line between the items.
/// Used by the Route overlay for the stars of the route (Overlays/Layouts/route.axaml).
/// </summary>
public sealed class SpreadRow : Panel
{
    public static readonly StyledProperty<double> MinSpacingProperty =
        AvaloniaProperty.Register<SpreadRow, double>(nameof(MinSpacing), 3);

    /// <summary>The least space between two items.</summary>
    public double MinSpacing { get => GetValue(MinSpacingProperty); set => SetValue(MinSpacingProperty, value); }

    static SpreadRow() => AffectsMeasure<SpreadRow>(MinSpacingProperty);

    /// <summary>How many items are shown and the space between them, for a row of the given width.</summary>
    public static (int Shown, double Gap) Plan(double width, double itemWidth, double minSpacing, int count)
    {
        if (itemWidth <= 0 || count <= 0) return (0, 0);
        var fit = Math.Max(1, (int)Math.Floor((width + minSpacing) / (itemWidth + minSpacing)));
        var shown = Math.Min(fit, count);
        return (shown, shown > 1 ? Math.Max(minSpacing, (width - shown * itemWidth) / (shown - 1)) : 0);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = 0, h = 0;
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
            w = Math.Max(w, child.DesiredSize.Width);
            h = Math.Max(h, child.DesiredSize.Height);
        }
        var total = Children.Count * w + Math.Max(0, Children.Count - 1) * MinSpacing;
        return new Size(double.IsInfinity(availableSize.Width) ? total : Math.Min(total, availableSize.Width), h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double w = 0;
        foreach (var child in Children) w = Math.Max(w, child.DesiredSize.Width);
        if (w <= 0) return finalSize;

        var (shown, gap) = Plan(finalSize.Width, w, MinSpacing, Children.Count);
        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            child.IsVisible = i < shown;
            if (i < shown) child.Arrange(new Rect(i * (w + gap), 0, w, finalSize.Height));
        }
        return finalSize;
    }
}

/// <summary>
/// The thin lines between the items of a <see cref="SpreadRow"/> of <see cref="Count"/> items, each <see cref="ItemWidth"/>
/// wide. Put it in the same cell, before the row, so the items are drawn over it. One item gives no line.
/// </summary>
public sealed class SpreadLines : Control
{
    public static readonly StyledProperty<int> CountProperty = AvaloniaProperty.Register<SpreadLines, int>(nameof(Count));
    public static readonly StyledProperty<double> ItemWidthProperty = AvaloniaProperty.Register<SpreadLines, double>(nameof(ItemWidth), 20);
    public static readonly StyledProperty<double> MinSpacingProperty = AvaloniaProperty.Register<SpreadLines, double>(nameof(MinSpacing), 3);
    public static readonly StyledProperty<IBrush?> BrushProperty = AvaloniaProperty.Register<SpreadLines, IBrush?>(nameof(Brush));

    public int Count { get => GetValue(CountProperty); set => SetValue(CountProperty, value); }
    public double ItemWidth { get => GetValue(ItemWidthProperty); set => SetValue(ItemWidthProperty, value); }
    public double MinSpacing { get => GetValue(MinSpacingProperty); set => SetValue(MinSpacingProperty, value); }
    public IBrush? Brush { get => GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    static SpreadLines() => AffectsRender<SpreadLines>(CountProperty, ItemWidthProperty, MinSpacingProperty, BrushProperty);

    public override void Render(DrawingContext context)
    {
        if (Brush is not { } brush) return;
        var (shown, gap) = SpreadRow.Plan(Bounds.Width, ItemWidth, MinSpacing, Count);
        if (shown < 2 || gap < 8) return;
        var pen = new Pen(brush, 1);
        var y = Math.Round(Bounds.Height / 2) + 0.5;
        for (var i = 0; i < shown - 1; i++)
        {
            var x = i * (ItemWidth + gap) + ItemWidth;
            context.DrawLine(pen, new Point(x + 2, y), new Point(x + gap - 2, y));
        }
    }
}
