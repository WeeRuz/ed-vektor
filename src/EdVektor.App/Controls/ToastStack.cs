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
/// Lays toasts out from the top down, newest at the top, and moves them smoothly (WeeRuz 2026-11-24): a new toast
/// slides in from the side (from outside the panel, so from the screen's edge when the panel sits against it) while
/// the older ones glide down to make room. A toast whose time is up (<see cref="IStackToast.IsLeaving"/>) glides up
/// behind the others and out of the panel. Used as the items panel of the toast overlay's ItemsControl
/// (Overlays/Layouts/toasts.axaml). The panel keeps its own size, so the overlay window never changes size.
/// </summary>
public sealed class ToastStack : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<ToastStack, double>(nameof(Spacing), 8);

    /// <summary>Slide in from the left instead of the right.</summary>
    public static readonly StyledProperty<bool> FromLeftProperty =
        AvaloniaProperty.Register<ToastStack, bool>(nameof(FromLeft));

    /// <summary>How long sliding in, gliding down and gliding away take.</summary>
    public static readonly StyledProperty<TimeSpan> DurationProperty =
        AvaloniaProperty.Register<ToastStack, TimeSpan>(nameof(Duration), TimeSpan.FromMilliseconds(450));

    private readonly HashSet<IStackToast> _watched = [];

    static ToastStack()
    {
        AffectsArrange<ToastStack>(SpacingProperty);
        AffectsMeasure<ToastStack>(SpacingProperty);
    }

    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }
    public bool FromLeft { get => GetValue(FromLeftProperty); set => SetValue(FromLeftProperty, value); }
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
        // Children are in the list's order, oldest first: the newest is placed at the top.
        double y = 0;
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
                Place(child, -h - Spacing, finalSize.Width);
                continue;
            }
            child.ZIndex = 0;
            Place(child, y, finalSize.Width);
            y += h + Spacing;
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

    private void Place(Control child, double y, double width)
    {
        if (child.RenderTransform is TranslateTransform t && t.Transitions is { Count: > 0 })
        {
            if (Math.Abs(t.Y - y) > 0.5) t.Y = y;
            return;
        }

        // A new toast: start outside the panel at its place, then slide in.
        var outside = (width + 40) * (FromLeft ? -1 : 1);
        t = new TranslateTransform(outside, y);
        var easing = new CubicEaseOut();
        t.Transitions =
        [
            new DoubleTransition { Property = TranslateTransform.XProperty, Duration = Duration, Easing = easing },
            new DoubleTransition { Property = TranslateTransform.YProperty, Duration = Duration, Easing = new CubicEaseInOut() },
        ];
        child.RenderTransform = t;
        // After the first frame drawn outside, so the move in is animated.
        DispatcherTimer.RunOnce(() => t.X = 0, TimeSpan.FromMilliseconds(30));
    }
}
