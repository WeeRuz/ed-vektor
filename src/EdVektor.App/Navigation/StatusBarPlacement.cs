namespace EdVektor.App.Navigation;

/// <summary>Where the status bar sits in the main window. Chosen in Settings.</summary>
public enum StatusBarPlacement
{
    /// <summary>A thin strip along the bottom edge of the window (under the dock in the Dock layout).</summary>
    Bottom,

    /// <summary>An instrument strip right under the top bar.</summary>
    Top,

    /// <summary>A column of readouts along the right edge.</summary>
    Side,

    /// <summary>Not shown.</summary>
    Hidden,
}
