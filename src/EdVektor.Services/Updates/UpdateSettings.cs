namespace EdVektor.Services.Updates;

/// <summary>Updates (Settings › Updates): whether to look for a new version, and the one you chose to skip.</summary>
public sealed class UpdateSettings
{
    /// <summary>Look for a new release when the app starts, and every few hours while it runs. Installing is always your choice.</summary>
    public bool CheckAutomatically { get; set; } = true;

    /// <summary>A version you said "Skip" to: no reminder for it, only for a newer one. Still installable by hand.</summary>
    public string? SkippedVersion { get; set; }

    /// <summary>When GitHub was last asked.</summary>
    public DateTimeOffset? LastCheck { get; set; }

    public UpdateSettings Normalize()
    {
        if (string.IsNullOrWhiteSpace(SkippedVersion)) SkippedVersion = null;
        return this;
    }
}
