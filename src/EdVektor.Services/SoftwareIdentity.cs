namespace EdVektor.Services;

/// <summary>
/// How the app names itself to the services: EDDN softwareName, EDSM fromSoftware, Inara appName and the
/// User-Agent header. The name must stay the same over time; EDDN and Inara recognise (and can block)
/// software by it.
/// </summary>
public sealed record SoftwareIdentity(string Name, string Version)
{
    public const string AppName = "ED Vektor";

    public static SoftwareIdentity Create(string? version) =>
        new(AppName, string.IsNullOrWhiteSpace(version) ? "0.0.0-dev" : version.Split('+')[0].Trim());

    /// <summary>"EDVektor/0.1.0".</summary>
    public string UserAgent => $"EDVektor/{Version}";

    /// <summary>A pre-release version (0.2.0-dev, 1.0.0-beta.1): EDDN wants those on its test schemas.</summary>
    public bool IsPrerelease => Version.Split('+')[0].Contains('-');
}
