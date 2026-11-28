using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace EdVektor.App.Controls;

/// <summary>A toast as <see cref="ToastStack"/> sees it: whether its time is up.</summary>
public interface IStackToast : INotifyPropertyChanged
{
    bool IsLeaving { get; }
}

/// <summary>
/// Lays toasts out newest first, nearest the edge they come in from, and moves them smoothly (WeeRuz 2026-11-24): a new
/// toast slides in from <see cref="Edge"/> (from outside the panel, so from outside the screen when the strip sits
/// against that edge) while the older ones glide away from it to make room. Against the left, right or top edge the
/// newest is at the top and the older ones glide down; against the bottom edge the newest is at the bottom and they
/// glide up. A toast whose time is up (<see cref="IStackToast.IsLeaving"/>) glides up behind the others and out. Used as the items panel of the toast overlay's ItemsControl
/// (Overlays/Layouts/toasts.axaml). The panel keeps its own size, so the overlay window never changes size.
/// </summary>
public sealed class ToastStack : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<ToastStack, double>(nameof(Spacing), 8);

    /// <summary>The screen edge toasts come in from.</summary>
    public static readonly StyledProperty<EdVektor.Services.Ui.ScreenEdge> EdgeProperty =
        AvaloniaProperty.Register<ToastStack, EdVektor.Services.Ui.ScreenEdge>(nameof(Edge));

    /// <summary>Older layouts: slide in from the left (the same as Edge Left).</summary>
    public static readonly StyledProperty<bool> FromLeftProperty =
        AvaloniaProperty.Register<ToastStack, bool>(nameof(FromLeft));

    /// <summary>How long sliding in, gliding down and gliding away take.</summary>
    public static readonly StyledProperty<TimeSpan> DurationProperty =
        AvaloniaProperty.Register<ToastStack, TimeSpan>(nameof(Duration), TimeSpan.FromMilliseconds(450));

    private readonly HashSet<IStackToast> _watched = [];

    static ToastStack()
    {
        AffectsArrange<ToastStack>(SpacingProperty, EdgeProperty);
        AffectsMeasure<ToastStack>(SpacingProperty);
    }

    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }
    public bool FromLeft { get => GetValue(FromLeftProperty); set => SetValue(FromLeftProperty, value); }
    public EdVektor.Services.Ui.ScreenEdge Edge { get => GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }

    private EdVektor.Services.Ui.ScreenEdge From => FromLeft ? EdVektor.Services.Ui.ScreenEdge.Left : Edge;
    public TimeSpan Duration { get => GetValue(DurationProperty); set => SetValue(DurationProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 0, widest = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            height += child.DesiredSize.Height + Spacing;
            widest = Math.Max(widest, child.DesiredSize.Width);
        }
        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : widest,
            double.IsFinite(availableSize.Height) ? availableSize.Height : Math.Max(0, height - Spacing));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Children are in the list's order, oldest first: the newest is placed nearest the edge.
        var fromBottom = From == EdVektor.Services.Ui.ScreenEdge.Bottom;
        var at = fromBottom ? finalSize.Height : 0.0;
        var alive = new HashSet<IStackToast>();
        for (var i = Children.Count - 1; i >= 0; i--)
        {
            var child = Children[i];
            var h = child.DesiredSize.Height;
            // Every toast sits at the top and is moved to its place by its transform, so a new place is glided to.
            child.Arrange(new Rect(0, 0, finalSize.Width, h));
            var toast = Watch(child);
            if (toast is not null) alive.Add(toast);
            if (toast?.IsLeaving == true)
            {
                // Up behind the others and out over the top.
                child.ZIndex = -1;
                Place(child, -h - Spacing, finalSize);
                continue;
            }
            child.ZIndex = 0;
            if (fromBottom)
            {
                at -= h;
                Place(child, at, finalSize);
                at -= Spacing;
            }
            else
            {
                Place(child, at, finalSize);
                at += h + Spacing;
            }
        }
        foreach (var gone in _watched.Where(t => !alive.Contains(t)).ToList())
        {
            gone.PropertyChanged -= ToastChanged;
            _watched.Remove(gone);
        }
        return finalSize;
    }

    private IStackToast? Watch(Control child)
    {
        if (child.DataContext is not IStackToast toast) return null;
        if (_watched.Add(toast)) toast.PropertyChanged += ToastChanged;
        return toast;
    }

    private void ToastChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IStackToast.IsLeaving)) InvalidateArrange();
    }

    private void Place(Control child, double y, Size panel)
    {
        if (child.RenderTransform is TranslateTransform t && t.Transitions is { Count: > 0 })
        {
            if (Math.Abs(t.Y - y) > 0.5) t.Y = y;
            return;
        }

        // A new toast: start outside the panel on the side of its edge, then slide in to its place.
        var h = child.DesiredSize.Height;
        var (sx, sy) = From switch
        {
            EdVektor.Services.Ui.ScreenEdge.Left => (-(panel.Width + 40), y),
            EdVektor.Services.Ui.ScreenEdge.Top => (0.0, -(h + 40)),
            EdVektor.Services.Ui.ScreenEdge.Bottom => (0.0, panel.Height + 40),
            _ => (panel.Width + 40, y),
        };
        t = new TranslateTransform(sx, sy);
        t.Transitions =
        [
            new DoubleTransition { Property = TranslateTransform.XProperty, Duration = Duration, Easing = new CubicEaseOut() },
            new DoubleTransition { Property = TranslateTransform.YProperty, Duration = Duration, Easing = new CubicEaseInOut() },
        ];
        child.RenderTransform = t;
        // After the first frame drawn outside, so the move in is animated.
        DispatcherTimer.RunOnce(() =>
        {
            t.X = 0;
            // Not moved meanwhile (a newer toast moves it on at once): go to its place.
            if (Math.Abs(t.Y - sy) < 0.5) t.Y = y;
        }, TimeSpan.FromMilliseconds(30));
    }
}
