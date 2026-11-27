using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class SystemStripView : UserControl
{
    /// <summary>
    /// The rows view grows with its content and wraps long rows instead of scrolling inside a box (the Body page,
    /// which scrolls as a whole). Off on Exploration, where the rows scroll in a box of their own.
    /// </summary>
    public static readonly StyledProperty<bool> FloatingProperty = AvaloniaProperty.Register<SystemStripView, bool>(nameof(Floating));

    /// <summary>The orrery fills the room the page gives it (Exploration, where it replaces the list).</summary>
    public static readonly StyledProperty<bool> FillProperty = AvaloniaProperty.Register<SystemStripView, bool>(nameof(Fill));

    public bool Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    /// <summary>The height of the rows box when not floating.</summary>
    public const double RowsMaxHeight = 520;

    /// <summary>How often the orrery's bodies move on along their orbits.</summary>
    private static readonly TimeSpan OrreryTick = TimeSpan.FromSeconds(10);

    private readonly DispatcherTimer _orreryTimer;

    public SystemStripView()
    {
        InitializeComponent();
        Apply();
        _orreryTimer = new DispatcherTimer { Interval = OrreryTick };
        _orreryTimer.Tick += (_, _) =>
        {
            // Pages stay made while another page is open: only move the bodies where they can be seen.
            if (IsEffectivelyVisible && DataContext is ISystemStrip { View.IsOrrery: true } strip) strip.Orrery.Update(DateTimeOffset.UtcNow);
        };
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _orreryTimer.Start();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _orreryTimer.Stop();
    }

    public bool Floating { get => GetValue(FloatingProperty); set => SetValue(FloatingProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FloatingProperty || change.Property == FillProperty) Apply();
    }

    private void Apply()
    {
        if (OrreryBox is { } box) box.Height = Fill ? double.NaN : Floating ? 680 : 560;
        if (RowsScroller is not { } s) return;
        s.MaxHeight = Floating ? double.PositiveInfinity : RowsMaxHeight;
        s.HorizontalScrollBarVisibility = Floating ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        s.VerticalScrollBarVisibility = Floating ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
    }
}
