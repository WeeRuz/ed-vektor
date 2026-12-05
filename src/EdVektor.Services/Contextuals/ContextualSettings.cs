using EdVektor.Journal;

namespace EdVektor.Services.Contextuals;

/// <summary>A page of the app: a section (its SectionId as text) and, for a section with pages of its own, which one.</summary>
/// <param name="Section">The section's id, e.g. "Exploration".</param>
/// <param name="Tab">The page's key inside the section, e.g. "current"; null: leave the section on the page it has.</param>
public sealed record PageRef(string Section, string? Tab = null)
{
    /// <summary>The same page; a rule without a tab matches the section on whatever page it is on.</summary>
    public bool Covers(PageRef current) =>
        string.Equals(Section, current.Section, StringComparison.Ordinal) && (Tab is null || Tab == current.Tab);
}

/// <summary>For one place or screen in the game: whether the app opens a page there, and which.</summary>
public sealed class PageRule
{
    /// <summary>The <see cref="GameMode"/> as text, or <see cref="ContextualSettings.GameClosed"/>.</summary>
    public string Mode { get; set; } = "";
    public bool On { get; set; }
    /// <summary>The section's id; null or empty: none chosen.</summary>
    public string? Section { get; set; }
    /// <summary>The page inside the section; null: the page the section is on.</summary>
    public string? Tab { get; set; }

    public PageRef? Target => On && !string.IsNullOrWhiteSpace(Section) ? new PageRef(Section, string.IsNullOrWhiteSpace(Tab) ? null : Tab) : null;
}

/// <summary>System › App Contextuals: what the app does by itself as you move about the game.</summary>
public sealed class ContextualSettings
{
    /// <summary>Open a page by itself when the game's view changes.</summary>
    public bool SwitchPages { get; set; } = true;

    /// <summary>
    /// Lock view: no page opens by itself until unlocked (the lock button at the right of the section menu). Kept
    /// across restarts like every other setting, and shown lit while on.
    /// </summary>
    public bool Locked { get; set; }

    /// <summary>No switching while you use the app (its window in front and touched in the last few seconds).</summary>
    public bool HoldWhileUsing { get; set; } = true;

    /// <summary>When the view ends and the next one has no page, go back to the page you had before the switch.</summary>
    public bool GoBack { get; set; }

    /// <summary>
    /// Jump screen: while the frame shift drive charges for and makes a jump to another system, the system pages
    /// (Exploration › Current system, Body) give way to an empty screen with a bar that follows the charge and the jump.
    /// </summary>
    public bool JumpScreen { get; set; } = true;

    /// <summary>The jump screen covers every page, not only the system pages.</summary>
    public bool JumpScreenEverywhere { get; set; }

    /// <summary>A rule per game view, in <see cref="GameModes.All"/> order.</summary>
    public List<PageRule> Pages { get; set; } = [];

    /// <summary>The rule for the game closing (the journal's Shutdown): no <see cref="GameMode"/> of its own.</summary>
    public const string GameClosed = "GameClosed";

    /// <summary>Every view a rule can be for: the game's views, then the game closing.</summary>
    public static readonly IReadOnlyList<string> Keys = [.. GameModes.All.Select(m => m.ToString()), GameClosed];

    /// <summary>The rule key of a view; null (the game closed) is <see cref="GameClosed"/>.</summary>
    public static string Key(GameMode? mode) => mode?.ToString() ?? GameClosed;

    public static string Label(GameMode? mode) => mode is { } m ? GameModes.Label(m) : "Game closed";

    /// <summary>Every game view has one rule, in order; unknown views are dropped, missing ones get the default.</summary>
    public ContextualSettings Normalize()
    {
        Pages ??= [];
        var byMode = new Dictionary<string, PageRule>();
        foreach (var r in Pages)
            if (r is not null && Keys.Contains(r.Mode) && !byMode.ContainsKey(r.Mode)) byMode[r.Mode] = r;
        Pages = [.. Keys.Select(k => byMode.TryGetValue(k, out var r) ? r : Default(k == GameClosed ? null : Enum.Parse<GameMode>(k)))];
        return this;
    }

    /// <summary>The rule for a view; null: the game closed.</summary>
    public PageRule Rule(GameMode? mode) => Pages.First(p => p.Mode == Key(mode));

    /// <summary>
    /// The page each view starts with: filled in so ticking the box is enough. Only the obvious ones are ticked
    /// (docked: the market, the FSS: the system, mapping: the body); the others wait for you. Null: the game closed,
    /// which suggests the Bridge's This session page.
    /// </summary>
    public static PageRule Default(GameMode? mode)
    {
        var (on, section, tab) = mode switch
        {
            GameMode.MainMenu => (false, "Dashboard", (string?)null),
            GameMode.Docked => (true, "Market", "station"),
            GameMode.StationMenu => (false, "Market", "station"),
            GameMode.Space => (false, "Dashboard", null),
            GameMode.Supercruise => (false, "Navigation", "route"),
            GameMode.Planet => (false, "Exobiology", null),
            GameMode.GalaxyMap => (false, "Navigation", "galaxy"),
            GameMode.SystemMap => (false, "Exploration", "current"),
            GameMode.Fss => (true, "Exploration", "current"),
            GameMode.Dss => (true, "Body", null),
            GameMode.Codex => (false, "Discoveries", "codex"),
            null => (false, "Dashboard", "session"),
            _ => (false, null, null),
        };
        return new PageRule { Mode = Key(mode), On = on, Section = section, Tab = tab };
    }
}
