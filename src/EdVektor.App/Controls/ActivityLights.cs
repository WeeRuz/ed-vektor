using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace EdVektor.App.Controls;

/// <summary>
/// Two small triangles for one outside service: the upper one lights when something goes out, the
/// lower one when something comes in. Colours come from the theme through styles.
/// </summary>
public sealed class ActivityLights : Control
{
    public static readonly StyledProperty<bool> OutProperty = AvaloniaProperty.Register<ActivityLights, bool>(nameof(Out));
    public static readonly StyledProperty<bool> InProperty = AvaloniaProperty.Register<ActivityLights, bool>(nameof(In));
    public static readonly StyledProperty<bool> IsOffProperty = AvaloniaProperty.Register<ActivityLights, bool>(nameof(IsOff));
    public static readonly StyledProperty<bool> IsErrorProperty = AvaloniaProperty.Register<ActivityLights, bool>(nameof(IsError));
    public static readonly StyledProperty<bool> ShowOutProperty = AvaloniaProperty.Register<ActivityLights, bool>(nameof(ShowOut), true);

    public static readonly StyledProperty<IBrush?> OutBrushProperty = AvaloniaProperty.Register<ActivityLights, IBrush?>(nameof(OutBrush));
    public static readonly StyledProperty<IBrush?> InBrushProperty = AvaloniaProperty.Register<ActivityLights, IBrush?>(nameof(InBrush));
    public static readonly StyledProperty<IBrush?> IdleBrushProperty = AvaloniaProperty.Register<ActivityLights, IBrush?>(nameof(IdleBrush));
    public static readonly StyledProperty<IBrush?> OffBrushProperty = AvaloniaProperty.Register<ActivityLights, IBrush?>(nameof(OffBrush));
    public static readonly StyledProperty<IBrush?> ErrorBrushProperty = AvaloniaProperty.Register<ActivityLights, IBrush?>(nameof(ErrorBrush));

    static ActivityLights()
    {
        AffectsRender<ActivityLights>(OutProperty, InProperty, IsOffProperty, IsErrorProperty, ShowOutProperty,
            OutBrushProperty, InBrushProperty, IdleBrushProperty, OffBrushProperty, ErrorBrushProperty);
        AffectsMeasure<ActivityLights>(ShowOutProperty);
    }

    public bool Out { get => GetValue(OutProperty); set => SetValue(OutProperty, value); }
    public bool In { get => GetValue(InProperty); set => SetValue(InProperty, value); }
    public bool IsOff { get => GetValue(IsOffProperty); set => SetValue(IsOffProperty, value); }
    public bool IsError { get => GetValue(IsErrorProperty); set => SetValue(IsErrorProperty, value); }
    /// <summary>False for a receive-only stream (EDDN): only the "in" light is drawn.</summary>
    public bool ShowOut { get => GetValue(ShowOutProperty); set => SetValue(ShowOutProperty, value); }

    public IBrush? OutBrush { get => GetValue(OutBrushProperty); set => SetValue(OutBrushProperty, value); }
    public IBrush? InBrush { get => GetValue(InBrushProperty); set => SetValue(InBrushProperty, value); }
    public IBrush? IdleBrush { get => GetValue(IdleBrushProperty); set => SetValue(IdleBrushProperty, value); }
    public IBrush? OffBrush { get => GetValue(OffBrushProperty); set => SetValue(OffBrushProperty, value); }
    public IBrush? ErrorBrush { get => GetValue(ErrorBrushProperty); set => SetValue(ErrorBrushProperty, value); }

    private const double W = 7, H = 4.5, Gap = 2.5;

    protected override Size MeasureOverride(Size availableSize) => new(W, ShowOut ? H * 2 + Gap : H);

    public override void Render(DrawingContext context)
    {
        var idle = IsOff ? OffBrush : IsError ? ErrorBrush : IdleBrush;
        var top = (Bounds.Height - (ShowOut ? H * 2 + Gap : H)) / 2;
        if (ShowOut)
        {
            context.DrawGeometry(Out && !IsOff ? OutBrush : idle, null, Triangle(top, up: true));
            top += H + Gap;
        }
        context.DrawGeometry(In && !IsOff ? InBrush : idle, null, Triangle(top, up: false));
    }

    private static StreamGeometry Triangle(double top, bool up)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        if (up)
        {
            c.BeginFigure(new Point(W / 2, top), true);
            c.LineTo(new Point(W, top + H));
            c.LineTo(new Point(0, top + H));
        }
        else
        {
            c.BeginFigure(new Point(0, top), true);
            c.LineTo(new Point(W, top));
            c.LineTo(new Point(W / 2, top + H));
        }
        c.EndFigure(true);
        return g;
    }
}
