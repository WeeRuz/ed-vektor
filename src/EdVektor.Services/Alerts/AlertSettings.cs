namespace EdVektor.Services.Alerts;

/// <summary>The alert settings (System › Alerts), saved with the app's settings.</summary>
public sealed class AlertSettings
{
    public const double MinSeconds = 3, MaxSeconds = 20;
    public const int MinShown = 1, MaxShownLimit = 5;

    /// <summary>All alerts on or off.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long a toast stays before it fades, in seconds.</summary>
    public double Seconds { get; set; } = 7;

    /// <summary>How many toasts are on screen at once; more push the oldest out.</summary>
    public int MaxShown { get; set; } = 3;

    /// <summary>Toasts slide in from the left (the strip is at the left edge) instead of the right.</summary>
    public bool FromLeft { get; set; }

    /// <summary>
    /// Toasts show even while the game is not the window in front. Off: they follow the overlays' rule (only with
    /// the game in front). The voice speaks either way.
    /// </summary>
    public bool ShowWithoutGame { get; set; }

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
