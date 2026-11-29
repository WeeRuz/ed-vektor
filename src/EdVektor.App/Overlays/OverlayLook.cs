using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Media;

namespace EdVektor.App.Overlays;

/// <summary>
/// The opacity of an overlay is the opacity of its background (WeeRuz 2026-11-29): the dark panel behind the text
/// fades, the text, bars and frame stay fully visible. A layout's root is a Border with the panel colour as its
/// Background; this scales that colour's alpha. The layout's own colour is remembered, so the opacity can change
/// again without the alpha compounding.
/// </summary>
public static class OverlayLook
{
    private static readonly ConditionalWeakTable<Border, IBrush> Originals = [];

    /// <summary>
    /// Sets the background of a layout's root (a Border with a solid colour) to its own colour times
    /// <paramref name="opacity"/>. Any other root is left as it is.
    /// </summary>
    public static void ApplyBackground(Control? root, double opacity)
    {
        if (root is not Border border) return;
        if (!Originals.TryGetValue(border, out var original))
        {
            if (border.Background is not ISolidColorBrush) return;
            original = border.Background;
            Originals.Add(border, original);
        }
        if (original is not ISolidColorBrush solid) return;
        border.Background = opacity >= 1
            ? original
            : new SolidColorBrush(solid.Color, solid.Opacity * Math.Clamp(opacity, 0, 1)).ToImmutable();
    }

    /// <summary>The same for every overlay in the overlay list (the layout roots in <paramref name="list"/>).</summary>
    public static void ApplyBackgroundToChildren(Panel? list, double opacity)
    {
        if (list is null) return;
        foreach (var child in list.Children) ApplyBackground(child, opacity);
    }
}
