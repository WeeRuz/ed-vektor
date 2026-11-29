using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Controls;

/// <summary>
/// A column heading that sorts its list when clicked (and turns the order round on the next click), with an arrow on the
/// column the list is sorted by. Bind <see cref="Sort"/> to the list's <see cref="ColumnSort{T}"/>; the heading looks like
/// the plain "th" headings and lights up in the accent colour when hovered or active.
/// </summary>
public sealed class SortHeader : Button
{
    public static readonly StyledProperty<object?> SortProperty = AvaloniaProperty.Register<SortHeader, object?>(nameof(Sort));
    public static readonly StyledProperty<string> KeyProperty = AvaloniaProperty.Register<SortHeader, string>(nameof(Key), "");
    public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<SortHeader, string>(nameof(Text), "");
    public static readonly StyledProperty<bool> NumericProperty = AvaloniaProperty.Register<SortHeader, bool>(nameof(Numeric));

    private readonly TextBlock _label = new();
    private ISortState? _state;

    static SortHeader()
    {
        SortProperty.Changed.AddClassHandler<SortHeader>((h, _) => h.Hook());
        KeyProperty.Changed.AddClassHandler<SortHeader>((h, _) => h.Refresh());
        TextProperty.Changed.AddClassHandler<SortHeader>((h, _) => h.Refresh());
        NumericProperty.Changed.AddClassHandler<SortHeader>((h, _) => h.Layout());
    }

    public SortHeader()
    {
        Padding = default;
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);
        Content = _label;
        _label.Classes.Add("th");
        PointerEntered += (_, _) => Paint(true);
        PointerExited += (_, _) => Paint(false);
    }

    /// <summary>The list's <see cref="ColumnSort{T}"/>.</summary>
    public object? Sort { get => GetValue(SortProperty); set => SetValue(SortProperty, value); }
    public string Key { get => GetValue(KeyProperty); set => SetValue(KeyProperty, value); }
    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    /// <summary>Right-aligned like the numbers under it.</summary>
    public bool Numeric { get => GetValue(NumericProperty); set => SetValue(NumericProperty, value); }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override void OnClick()
    {
        base.OnClick();
        _state?.Click(Key);
    }

    private void Hook()
    {
        if (_state is not null) _state.Changed -= Refresh;
        _state = Sort as ISortState;
        if (_state is not null) _state.Changed += Refresh;
        Refresh();
    }

    private void Layout()
    {
        if (Numeric) _label.Classes.Add("num"); else _label.Classes.Remove("num");
        HorizontalAlignment = Numeric ? Avalonia.Layout.HorizontalAlignment.Right : Avalonia.Layout.HorizontalAlignment.Left;
    }

    private void Refresh()
    {
        _label.Text = Text + _state?.Glyph(Key);
        Paint(IsPointerOver);
    }

    private void Paint(bool hover)
    {
        var lit = hover || _state?.Column == Key;
        if (lit && this.TryFindResource("AccentBrush", ActualThemeVariant, out var brush) && brush is IBrush b)
            _label.Foreground = b;
        else _label.ClearValue(TextBlock.ForegroundProperty);
    }
}
