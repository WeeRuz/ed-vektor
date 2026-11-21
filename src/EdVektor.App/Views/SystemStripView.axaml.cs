using Avalonia;
using Avalonia.Controls;

namespace EdVektor.App.Views;

public partial class SystemStripView : UserControl
{
    /// <summary>
    /// The rows view grows with its content and wraps long rows instead of scrolling inside a box (the Body page,
    /// which scrolls as a whole). Off on Exploration, where the rows scroll in a box of their own.
    /// </summary>
    public static readonly StyledProperty<bool> FloatingProperty = AvaloniaProperty.Register<SystemStripView, bool>(nameof(Floating));

    /// <summary>The height of the rows box when not floating.</summary>
    public const double RowsMaxHeight = 520;

    public SystemStripView()
    {
        InitializeComponent();
        Apply();
    }

    public bool Floating { get => GetValue(FloatingProperty); set => SetValue(FloatingProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FloatingProperty) Apply();
    }

    private void Apply()
    {
        if (RowsScroller is not { } s) return;
        s.MaxHeight = Floating ? double.PositiveInfinity : RowsMaxHeight;
        s.HorizontalScrollBarVisibility = Floating ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        s.VerticalScrollBarVisibility = Floating ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
    }
}
