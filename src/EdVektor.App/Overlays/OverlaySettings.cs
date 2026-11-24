namespace EdVektor.App.Overlays;

/// <summary>The in-game overlays: on or off, when they show, and each overlay's place, size and opacity.</summary>
public sealed class OverlaySettings
{
    /// <summary>All overlays on or off (Ctrl+Alt+H switches it from the game).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Overlays only show while Elite Dangerous is the window in front (or while they are being moved).</summary>
    public bool OnlyWithGame { get; set; } = true;

    /// <summary>Each overlay by its key.</summary>
    public Dictionary<string, OverlayItemSettings> Items { get; set; } = [];

    public OverlayItemSettings Item(string key)
    {
        if (!Items.TryGetValue(key, out var item) || item is null) Items[key] = item = new OverlayItemSettings();
        return item;
    }

    public OverlaySettings Normalize()
    {
        Items ??= [];
        foreach (var item in Items.Values) item?.Normalize();
        return this;
    }
}

/// <summary>One overlay's switch, place (screen pixels, top-left corner), size and opacity.</summary>
public sealed class OverlayItemSettings
{
    public const double MinScale = 0.6, MaxScale = 2.5, MinOpacity = 0.25;

    public bool Enabled { get; set; } = true;

    /// <summary>Null until the overlay has been moved: it opens at its default place.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }

    public double Scale { get; set; } = 1.0;
    public double Opacity { get; set; } = 1.0;

    public void Normalize()
    {
        Scale = double.IsFinite(Scale) ? Math.Clamp(Scale, MinScale, MaxScale) : 1.0;
        Opacity = double.IsFinite(Opacity) ? Math.Clamp(Opacity, MinOpacity, 1.0) : 1.0;
    }
}
