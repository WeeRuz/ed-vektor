using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace EdVektor.App.Controls;

/// <summary>
/// One icon from the app's icon set (Assets/Icons.axaml). The drawing is on a 24x24 grid and is
/// scaled to the control's size, but the line keeps its width in pixels, so icons look equally
/// sharp at 14 and at 40 pixels. Line width, caps and joins come from the theme.
/// </summary>
public sealed class Glyph : Control
{
    private const double Grid = 24;

    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<Glyph, Geometry?>(nameof(Data));

    /// <summary>Inherited like text colour, so a glyph takes the colour of the button it sits in.</summary>
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<Glyph>();

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<Glyph, double>(nameof(StrokeThickness), 1.5);

    public static readonly StyledProperty<PenLineCap> LineCapProperty =
        AvaloniaProperty.Register<Glyph, PenLineCap>(nameof(LineCap), PenLineCap.Round);

    public static readonly StyledProperty<PenLineJoin> LineJoinProperty =
        AvaloniaProperty.Register<Glyph, PenLineJoin>(nameof(LineJoin), PenLineJoin.Round);

    static Glyph()
    {
        AffectsRender<Glyph>(DataProperty, ForegroundProperty, StrokeThicknessProperty, LineCapProperty, LineJoinProperty);
    }

    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double StrokeThickness { get => GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public PenLineCap LineCap { get => GetValue(LineCapProperty); set => SetValue(LineCapProperty, value); }
    public PenLineJoin LineJoin { get => GetValue(LineJoinProperty); set => SetValue(LineJoinProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);

    public override void Render(DrawingContext context)
    {
        if (Data is null || Foreground is null)
            return;

        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0)
            return;

        var scale = size / Grid;
        var offset = new Vector((Bounds.Width - size) / 2, (Bounds.Height - size) / 2);
        // Thin lines read too light on small icons; the theme's width is for an 18 px icon.
        var width = StrokeThickness * Math.Clamp(Math.Sqrt(size / 18), 0.9, 1.35);
        var pen = new Pen(Foreground, width / scale, lineCap: LineCap, lineJoin: LineJoin);

        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset)))
            context.DrawGeometry(null, pen, Data);
    }
}
