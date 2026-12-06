namespace EdVektor.Services.Alerts;

/// <summary>The alert settings (System › Alerts), saved with the app's settings.</summary>
public sealed class AlertSettings
{
    public const double MinSeconds = 3, MaxSeconds = 20;
    public const int MinShown = 1, MaxShownLimit = 5;

    /// <summary>All alerts on or off.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long a toast stays before it glides away, in seconds.</summary>
    public double Seconds { get; set; } = 7;

    /// <summary>How many toasts are on screen at once; more wait for room.</summary>
    public int MaxShown { get; set; } = 3;

    /// <summary>
    /// The screen edge the toast strip sits against, and so the side toasts come in from. Set by moving the strip
    /// (System › Alerts › Toasts › Move): it snaps to the nearest edge.
    /// </summary>
    public EdVektor.Services.Ui.ScreenEdge Edge { get; set; } = EdVektor.Services.Ui.ScreenEdge.Right;

    /// <summary>Old setting (before the strip could be moved): from the left. Read once into <see cref="Edge"/>.</summary>
    public bool FromLeft { get; set; }

    /// <summary>
    /// Toasts show even while the game is not the window in front. Off: they follow the overlays' rule (only with
    /// the game in front). The voice speaks either way.
    /// </summary>
    public bool ShowWithoutGame { get; set; }

    /// <summary>Alerts you made yourself, in the order they were made.</summary>
    public List<CustomAlertDef> Custom { get; set; } = [];

    /// <summary>The alert being made or changed in the builder, kept between runs so nothing is lost.</summary>
    public CustomAlertDef? Draft { get; set; }

    /// <summary>The id of the own alert the builder is changing; null when it makes a new one.</summary>
    public string? DraftEditing { get; set; }

    /// <summary>The groups of the alert list that are opened (the rest are folded); none by default.</summary>
    public List<string> OpenGroups { get; set; } = [];

    /// <summary>Each kind's toast and voice switch, by <see cref="AlertKind.Key"/>.</summary>
    public Dictionary<string, AlertKindSettings> Kinds { get; set; } = [];

    /// <summary>The switches for <paramref name="kind"/> (its defaults until changed).</summary>
    public AlertKindSettings For(AlertKind kind)
    {
        if (!Kinds.TryGetValue(kind.Key, out var s) || s is null)
            Kinds[kind.Key] = s = new AlertKindSettings { Toast = kind.ToastByDefault, Voice = kind.VoiceByDefault };
        return s;
    }

    /// <summary>The kind gives a toast or speaks, so it is worth working out.</summary>
    public bool Wants(AlertKind kind) => Enabled && For(kind) is { } s && (s.Toast || s.Voice);

    public AlertSettings Normalize()
    {
        Kinds ??= [];
        OpenGroups ??= [];
        OpenGroups.RemoveAll(g => g is null);
        Custom ??= [];
        Custom.RemoveAll(c => c is null);
        foreach (var c in Custom) c.Normalize().Clean();
        Draft?.Normalize();
        if (DraftEditing is { } id && Custom.All(c => c.Id != id)) DraftEditing = null;
        if (FromLeft)
        {
            if (Edge == EdVektor.Services.Ui.ScreenEdge.Right) Edge = EdVektor.Services.Ui.ScreenEdge.Left;
            FromLeft = false;
        }
        if (!Enum.IsDefined(Edge)) Edge = EdVektor.Services.Ui.ScreenEdge.Right;
        Kinds.Remove("route_unknown"); // the alert was dropped
        foreach (var key in Kinds.Where(k => k.Value is null).Select(k => k.Key).ToList()) Kinds.Remove(key);
        Seconds = double.IsFinite(Seconds) ? Math.Clamp(Seconds, MinSeconds, MaxSeconds) : 7;
        MaxShown = Math.Clamp(MaxShown, MinShown, MaxShownLimit);
        return this;
    }
}

/// <summary>One kind's switches.</summary>
public sealed class AlertKindSettings
{
    public bool Toast { get; set; } = true;
    public bool Voice { get; set; } = true;
}
