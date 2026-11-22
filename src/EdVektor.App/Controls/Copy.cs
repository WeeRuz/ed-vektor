using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace EdVektor.App.Controls;

/// <summary>
/// <c>ui:Copy.OnClick="True"</c> on a TextBlock: a click copies its text (a commodity, station or system name), so it
/// can be pasted on another page or in the game. The name lights up on hover and flashes when copied. A row the
/// TextBlock sits in does not also get the click.
/// </summary>
public static class Copy
{
    public static readonly AttachedProperty<bool> OnClickProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("OnClick", typeof(Copy));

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
        e.Handled = true;
        if (string.IsNullOrWhiteSpace(t.Text) || TopLevel.GetTopLevel(t)?.Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(t.Text.Trim());
        t.Classes.Add("copied");
        DispatcherTimer.RunOnce(() => t.Classes.Remove("copied"), TimeSpan.FromMilliseconds(700));
    }
}
