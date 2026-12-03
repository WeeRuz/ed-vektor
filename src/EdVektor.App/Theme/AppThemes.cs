namespace EdVektor.App.Themes;

/// <summary>
/// One of the app's looks. Its colours are in <see cref="Source"/> (Theme/Themes/*.axaml, all with the same keys). The
/// swatches only draw the theme's card in Settings › Themes, which shows every theme, not just the one in use.
/// </summary>
public sealed record AppTheme(string Key, string Name, string Summary, string File,
    string Window, string Card, string Text, string Dim, string Accent, string Info)
{
    public Uri Source => new($"avares://EdVektor/Theme/Themes/{File}");

    /// <summary>Light panels and dark text: the built-in controls (text boxes, menus, scroll bars) use their light look too.</summary>
    public bool Light { get; init; }

    /// <summary>My theme only: when its file was last written, so an edit counts as a change that needs a restart.</summary>
    public long Stamp { get; init; }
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

    public static readonly AppTheme Federation = new("Federation", "Federation", "Federation navy with a clean blue accent and lavender for information.", "Federation.axaml",
        "#070B16", "#0E1628", "#EEF2FA", "#8C9BB8", "#5AA8FF", "#B39BFF");

    public static readonly AppTheme Empire = new("Empire", "Empire", "Imperial gold on warm charcoal, steel blue for information.", "Empire.axaml",
        "#0D0B0A", "#1A1612", "#F4EEE4", "#A8998A", "#E8B04A", "#8FB8E8");

    public static readonly AppTheme Alliance = new("Alliance", "Alliance", "Dark forest green with a bright lime accent, sky blue for information.", "Alliance.axaml",
        "#070D0A", "#0E1813", "#E8F3EC", "#8AA898", "#8BE34F", "#6FC3FF");

    public static readonly AppTheme DeepSpace = new("DeepSpace", "Deep Space", "Neutral black like the void, with a violet accent and cyan for information.", "DeepSpace.axaml",
        "#08080C", "#111119", "#ECEBF5", "#9290A8", "#9D7BFF", "#5FD0E8");

    public static readonly AppTheme Nebula = new("Nebula", "Nebula", "Deep plum and nebula magenta, blue for information.", "Nebula.axaml",
        "#0D0710", "#180E1D", "#F5EAF5", "#A88FAA", "#FF5FD2", "#7AA7FF");

    public static readonly AppTheme Daylight = new("Daylight", "Retina Burner", "A light theme: cool grey-white panels, deep cyan for what you can act on. For a bright room.", "Daylight.axaml",
        "#EEF2F5", "#FFFFFF", "#0F1A24", "#4E6070", "#0A8EA3", "#3563D6") { Light = true };

    public static readonly AppTheme Starport = new("Starport", "Eye Blaster", "A light theme: warm paper-white panels and the game's orange, blue for information.", "Starport.axaml",
        "#F4EFE8", "#FFFDF9", "#1F160D", "#6B5844", "#D86200", "#1F6FC2") { Light = true };

    public static readonly IReadOnlyList<AppTheme> All = [Vektor, EliteDangerous, Federation, Empire, Alliance, DeepSpace, Nebula, Daylight, Starport];

    /// <summary>The theme with this key; Vektor for none or one that no longer exists.</summary>
    public static AppTheme ByKey(string? key) =>
        (CustomTheme.IsCustom(key) ? CustomTheme.Theme(key!) : All.FirstOrDefault(t => t.Key == key)) ?? Vektor;
}
