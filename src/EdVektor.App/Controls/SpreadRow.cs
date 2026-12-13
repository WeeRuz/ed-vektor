using System;
using Avalonia;
using Avalonia.Controls;

namespace EdVektor.App.Controls;

/// <summary>
/// One row of equal small items. As many whole items as fit are shown; when more are given than fit, the shown ones are
/// spread so the first sits at the left edge and the last at the right edge (the same distance to the edge on both
/// sides). When everything fits, the items keep <see cref="MinSpacing"/> between them and sit to the left.
/// Used by the Route overlay for the stars of the route (Overlays/Layouts/route.axaml).
/// </summary>
public sealed class SpreadRow : Panel
{
    public static readonly StyledProperty<double> MinSpacingProperty =
        AvaloniaProperty.Register<SpreadRow, double>(nameof(MinSpacing), 3);

    /// <summary>The least space between two items.</summary>
    public double MinSpacing { get => GetValue(MinSpacingProperty); set => SetValue(MinSpacingProperty, value); }

    static SpreadRow() => AffectsMeasure<SpreadRow>(MinSpacingProperty);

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

        var fit = Math.Max(1, (int)Math.Floor((finalSize.Width + MinSpacing) / (w + MinSpacing)));
        var shown = Math.Min(fit, Children.Count);
        var gap = shown < Children.Count && shown > 1 ? (finalSize.Width - shown * w) / (shown - 1) : MinSpacing;
        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            child.IsVisible = i < shown;
            if (i < shown) child.Arrange(new Rect(i * (w + gap), 0, w, finalSize.Height));
        }
        return finalSize;
    }
}
