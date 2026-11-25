using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace EdVektor.App.Controls;

/// <summary>
/// <c>ui:Copy.OnClick="True"</c> on a TextBlock: a click copies its text (a commodity, station or system name), so it
/// can be pasted on another page or in the game. The name lights up on hover and flashes green when copied
/// (<see cref="Flash"/>, which the other pages that copy use too). A row the
/// TextBlock sits in does not also get the click.
/// </summary>
public static class Copy
{
    public static readonly AttachedProperty<bool> OnClickProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("OnClick", typeof(Copy));

    /// <summary>
    /// Copies the text put into this format instead, e.g. <c>{}{{{0}}}</c> copies "{FSDJump}" (Logbook's event names,
    /// for own alerts). The click still selects the row it is in.
    /// </summary>
    public static readonly AttachedProperty<string?> FormatProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>("Format", typeof(Copy));

    public static string? GetFormat(TextBlock t) => t.GetValue(FormatProperty);
    public static void SetFormat(TextBlock t, string? value) => t.SetValue(FormatProperty, value);

    static Copy() => OnClickProperty.Changed.AddClassHandler<TextBlock>(OnChanged);

    public static bool GetOnClick(TextBlock t) => t.GetValue(OnClickProperty);
    public static void SetOnClick(TextBlock t, bool value) => t.SetValue(OnClickProperty, value);

    private static void OnChanged(TextBlock t, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            t.Classes.Add("copy");
            t.Cursor = new Cursor(StandardCursorType.Hand);
            if (ToolTip.GetTip(t) is null) ToolTip.SetTip(t, "Click to copy");
            t.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Bubble, handledEventsToo: false);
        }
        else
        {
            t.Classes.Remove("copy");
            t.RemoveHandler(InputElement.PointerPressedEvent, OnPressed);
        }
    }

    private static async void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TextBlock t || !e.GetCurrentPoint(t).Properties.IsLeftButtonPressed) return;
        var format = GetFormat(t);
        if (format is null) e.Handled = true;
        if (string.IsNullOrWhiteSpace(t.Text) || TopLevel.GetTopLevel(t)?.Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(format is null ? t.Text.Trim() : string.Format(format, t.Text.Trim()));
        Flash(t);
    }

    /// <summary>Flashes what was copied green for a moment (a name, a row or a button), on every page that copies.</summary>
    public static void Flash(object? copied)
    {
        // Above local values (rows often set Background="Transparent" to take clicks), below nothing else.
        IDisposable? set = copied switch
        {
            TextBlock t => t.SetValue(TextBlock.ForegroundProperty, Good, BindingPriority.Animation),
            Panel p => p.SetValue(Panel.BackgroundProperty, Wash, BindingPriority.Animation),
            Border b => b.SetValue(Border.BackgroundProperty, Wash, BindingPriority.Animation),
            TemplatedControl c => c.SetValue(TemplatedControl.ForegroundProperty, Good, BindingPriority.Animation),
            _ => null,
        };
        if (set is not null) DispatcherTimer.RunOnce(set.Dispose, TimeSpan.FromMilliseconds(700));
    }

    private static IBrush Good => Application.Current?.TryFindResource("GoodBrush", out var b) == true && b is IBrush brush ? brush : Brushes.LightGreen;
    private static readonly IBrush Wash = new SolidColorBrush(Color.Parse("#405BE39A"));
}
