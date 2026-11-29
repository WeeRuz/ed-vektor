namespace EdVektor.Services.Accolades;

/// <summary>
/// The accolade toast and its voice (System › Alerts › Accolades), saved with the app's settings. The accolade toast
/// is its own strip, apart from the alert toasts: placed on its own, gold, with a star (WeeRuz 2026-11-27).
/// </summary>
public sealed class AccoladeSettings
{
    public const double MinSeconds = 3, MaxSeconds = 20;
    public const int MinShown = 1, MaxShownLimit = 4;

    /// <summary>Accolade toasts on or off (the page still counts everything).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long a toast stays, in seconds.</summary>
    public double Seconds { get; set; } = 8;

    /// <summary>How many accolade toasts are on screen at once; more wait for room.</summary>
    public int MaxShown { get; set; } = 2;

    /// <summary>The screen edge the strip is against (set by moving it); toasts come in from there. Top by default.</summary>
    public EdVektor.Services.Ui.ScreenEdge Edge { get; set; } = EdVektor.Services.Ui.ScreenEdge.Top;

    /// <summary>Toasts show even while the game is not in front.</summary>
    public bool ShowWithoutGame { get; set; }

    /// <summary>The voice says what was earned ("New record. Largest icy body, 4,212 km.").</summary>
    public bool Voice { get; set; } = true;

    /// <summary>A short chime plays with each toast (a fanfare for a rare find or a high milestone).</summary>
    public bool Sound { get; set; } = true;

    /// <summary>Sound volume, 0 to 1.</summary>
    public double Volume { get; set; } = 0.6;

    /// <summary>Records beaten give a toast.</summary>
    public bool Records { get; set; } = true;

    /// <summary>Rare finds give a toast.</summary>
    public bool Finds { get; set; } = true;

    /// <summary>Milestones give a toast.</summary>
    public bool Milestones { get; set; } = true;

    /// <summary>Completed Vektor Missions give a toast.</summary>
    public bool Missions { get; set; } = true;

    /// <summary>Whether an accolade of this kind is told.</summary>
    public bool Wants(AccoladeKind kind) => Enabled && kind switch
    {
        AccoladeKind.Record => Records,
        AccoladeKind.Find => Finds,
        AccoladeKind.Mission => Missions,
        _ => Milestones,
    };

    public AccoladeSettings Normalize()
    {
        Seconds = double.IsFinite(Seconds) ? Math.Clamp(Seconds, MinSeconds, MaxSeconds) : 8;
        MaxShown = Math.Clamp(MaxShown, MinShown, MaxShownLimit);
        Volume = double.IsFinite(Volume) ? Math.Clamp(Volume, 0, 1) : 0.6;
        if (!Enum.IsDefined(Edge)) Edge = EdVektor.Services.Ui.ScreenEdge.Top;
        return this;
    }
}
