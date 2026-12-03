namespace EdVektor.App.Themes;

/// <summary>
/// One of the app's looks. Its colours are in <see cref="Source"/> (Theme/Themes/*.axaml, all with the same keys). The
/// swatches only draw the theme's card in Settings › Themes, which shows every theme, not just the one in use.
/// </summary>
public sealed record AppTheme(string Key, string Name, string Summary, string File,
    string Window, string Card, string Text, string Dim, string Accent, string Info)
{
    public Uri Source => new($"avares://EdVektor/Theme/Themes/{File}");
}

/// <summary>The themes there are. A theme is picked in Settings › Themes and used from the next start.</summary>
public static class AppThemes
{
    public static readonly AppTheme Vektor = new("Vektor", "Vektor",
        "ED Vektor's own look. Blue-black glass and ice cyan for what you can act on.",
        "Vektor.axaml", "#0A0E13", "#111922", "#E6EEF5", "#8497A8", "#3DD9EB", "#7AA7FF");

    public static readonly AppTheme EliteDangerous = new("EliteDangerous", "Elite Dangerous",
        "The game's cockpit colours. Warm black panels and the HUD's orange, blue for information.",
        "EliteDangerous.axaml", "#0B0805", "#17110A", "#F5EADB", "#B38E68", "#FF7A00", "#5CB8FF");

    public static readonly IReadOnlyList<AppTheme> All = [Vektor, EliteDangerous];

    /// <summary>The theme with this key; Vektor for none or one that no longer exists.</summary>
    public static AppTheme ByKey(string? key) => All.FirstOrDefault(t => t.Key == key) ?? Vektor;
}
