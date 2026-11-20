namespace EdVektor.App.Navigation;

/// <summary>How the main window shows its menu. Chosen in Settings.</summary>
public enum MenuLayout
{
    /// <summary>Groups as tabs in the top bar, the open group's sections as tabs below it.</summary>
    Tabs,

    /// <summary>A rail of group icons on the left and a panel with the open group's sections.</summary>
    Rail,

    /// <summary>Every section as an icon in a grouped bar along the bottom.</summary>
    Dock,
}
