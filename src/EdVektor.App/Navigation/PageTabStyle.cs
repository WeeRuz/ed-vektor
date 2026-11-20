namespace EdVektor.App.Navigation;

/// <summary>How a section's own pages (Navigation: Current route, Galaxy plotter...) are shown. Chosen in Settings.</summary>
public enum PageTabStyle
{
    /// <summary>A third bar under the menu, with an accent line along its whole width.</summary>
    Bar,

    /// <summary>Tabs under the page title, underlined like the section tabs.</summary>
    Heading,

    /// <summary>A segmented switch to the right of the page title.</summary>
    Switch,

    /// <summary>A list down the left side of the page.</summary>
    Side,
}
