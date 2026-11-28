using Avalonia;
using Avalonia.Controls;

namespace EdVektor.App.Controls;

/// <summary>
/// Lays cards out in side-by-side columns, each column stacked top to bottom. A card goes in the
/// column named by <c>CardColumns.Column</c>; cards without one take turns. When the panel is too
/// narrow for every column to get <see cref="MinColumnWidth"/>, it falls back to fewer columns and
/// the cards keep their order. Cards never move between columns as their content grows. The last card of each
/// column stretches so that all columns end at the same height.
/// </summary>
public sealed class CardColumns : Panel
{
    public static readonly StyledProperty<int> ColumnsProperty =
        AvaloniaProperty.Register<CardColumns, int>(nameof(Columns), 2);

    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<CardColumns, double>(nameof(MinColumnWidth), 440);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<CardColumns, double>(nameof(Spacing), 16);

    public static readonly AttachedProperty<int> ColumnProperty =
        AvaloniaProperty.RegisterAttached<CardColumns, Control, int>("Column", -1);

    static CardColumns()
    {
        AffectsMeasure<CardColumns>(ColumnsProperty, MinColumnWidthProperty, SpacingProperty);
        AffectsParentMeasure<CardColumns>(ColumnProperty);
    }

    public int Columns { get => GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    public double MinColumnWidth { get => GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    public static int GetColumn(Control control) => control.GetValue(ColumnProperty);
    public static void SetColumn(Control control, int value) => control.SetValue(ColumnProperty, value);

    private int ColumnCount(double width)
    {
        var wanted = Math.Max(1, Columns);
        if (double.IsInfinity(width)) return wanted;
        var fits = (int)Math.Floor((width + Spacing) / (MinColumnWidth + Spacing));
        return Math.Clamp(fits, 1, wanted);
    }

    private double ColumnWidth(double width, int count) => Math.Max(0, (width - Spacing * (count - 1)) / count);

    /// <summary>The column each visible child goes in, in child order.</summary>
    private IEnumerable<(Control Child, int Column)> Placement(int count)
    {
        var next = 0;
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            int column;
            if (count == 1) column = 0;
            else
            {
                var pinned = GetColumn(child);
                column = pinned >= 0 ? Math.Min(pinned, count - 1) : next % count;
            }
            next++;
            yield return (child, column);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = ColumnCount(availableSize.Width);
        var colWidth = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : ColumnWidth(availableSize.Width, count);
        var heights = new double[count];
        var used = new bool[count];
        var widest = 0.0;

        foreach (var (child, column) in Placement(count))
        {
            child.Measure(new Size(colWidth, double.PositiveInfinity));
            if (used[column]) heights[column] += Spacing;
            heights[column] += child.DesiredSize.Height;
            used[column] = true;
            widest = Math.Max(widest, child.DesiredSize.Width);
        }

        var width = double.IsInfinity(colWidth) ? widest * count + Spacing * (count - 1) : availableSize.Width;
        return new Size(width, heights.DefaultIfEmpty(0).Max());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var count = ColumnCount(finalSize.Width);
        var colWidth = ColumnWidth(finalSize.Width, count);
        var placed = Placement(count).ToList();

        // Every column ends at the same line (WeeRuz: no ragged gaps): the last card of a shorter column grows to meet
        // the tallest column. With one column nothing grows.
        var bottoms = new double[count];
        var last = new Control?[count];
        foreach (var (child, column) in placed)
        {
            if (last[column] is not null) bottoms[column] += Spacing;
            bottoms[column] += child.DesiredSize.Height;
            last[column] = child;
        }
        var bottom = count > 1 ? bottoms.Max() : 0;

        var tops = new double[count];
        var used = new bool[count];
        foreach (var (child, column) in placed)
        {
            if (used[column]) tops[column] += Spacing;
            var height = child.DesiredSize.Height;
            if (count > 1 && child == last[column]) height += bottom - bottoms[column];
            child.Arrange(new Rect(column * (colWidth + Spacing), tops[column], colWidth, height));
            tops[column] += height;
            used[column] = true;
        }

        return finalSize;
    }
}
