namespace EdVektor.Services;

/// <summary>EDSM account for journal sync. <see cref="ToString"/> never shows the key.</summary>
public sealed record EdsmCredentials(string CommanderName, string ApiKey)
{
    public override string ToString() => $"EdsmCredentials {{ CommanderName = {CommanderName}, ApiKey = {SecretBox.Redact(ApiKey)} }}";
}

/// <summary>Inara account for profile sync. <see cref="ToString"/> never shows the key.</summary>
public sealed record InaraCredentials(string ApiKey, bool IsBeingDeveloped)
{
    public override string ToString() => $"InaraCredentials {{ ApiKey = {SecretBox.Redact(ApiKey)}, IsBeingDeveloped = {IsBeingDeveloped} }}";
}

public enum ServiceReadiness
{
    /// <summary>Switched off by the user.</summary>
    Off,
    /// <summary>Switched on, but something is missing (a key, a name, a sign-in).</summary>
    NeedsSetup,
    /// <summary>On and complete: the client may start.</summary>
    Ready,
}

/// <param name="Readiness">Off, missing something, or ready.</param>
/// <param name="Text">One line for the user: what it does now, or what is missing.</param>
public sealed record ServiceState(ServiceReadiness Readiness, string Text)
{
    public bool IsReady => Readiness == ServiceReadiness.Ready;
}

/// <summary>
/// What every service client works from: the user's choices with the secrets opened. Built from
/// <see cref="AccountSettings"/> whenever they change; immutable, so it can be handed to background threads.
/// A credentials value is null unless the service is switched on and fully set up.
/// </summary>
public sealed record ServiceConfig(
    SoftwareIdentity Software,
    bool EddnReceive,
    bool EddnShare,
    bool EddnPaused,
    bool EddnTestMode,
    EdsmCredentials? EdsmSync,
    bool EdsmSyncWanted,
    bool EdsmLookups,
    InaraCredentials? InaraSync,
    bool InaraSyncWanted,
    bool EdAstro,
    bool SpanshLookups)
{
    /// <summary>Everything off: what tests and screenshot runs use.</summary>
    public static ServiceConfig Off(SoftwareIdentity software) =>
        new(software, false, false, false, false, null, false, false, null, false, false, false);

    public static ServiceConfig From(AccountSettings a, SoftwareIdentity software)
    {
        var edsmKey = SecretBox.Open(a.Edsm.ApiKey);
        var edsmName = a.Edsm.CommanderName.Trim();
        var inaraKey = SecretBox.Open(a.Inara.ApiKey);
        return new ServiceConfig(
            software,
            EddnReceive: a.Eddn.Receive,
            EddnShare: a.Eddn.Share,
            EddnPaused: a.Eddn.Paused,
            EddnTestMode: a.Eddn.TestMode,
            EdsmSync: a.Edsm.Sync && edsmName.Length > 0 && edsmKey.Length > 0 ? new EdsmCredentials(edsmName, edsmKey) : null,
            EdsmSyncWanted: a.Edsm.Sync,
            EdsmLookups: a.Edsm.Lookups,
            InaraSync: a.Inara.Sync && inaraKey.Length > 0 ? new InaraCredentials(inaraKey, a.Inara.DeveloperMode) : null,
            InaraSyncWanted: a.Inara.Sync,
            EdAstro: a.EdAstro.Send,
            SpanshLookups: a.Spansh.Lookups);
    }

    /// <summary>EDDN messages go to the /test schemas: chosen by the user, or a pre-release build.</summary>
    public bool EddnForceTest => EddnTestMode || Software.IsPrerelease;

    /// <summary>Uploads to EDDN are allowed now.</summary>
    /// <summary>Sharing goes on while the live feed is paused: pausing only stops what comes in.</summary>
    public bool EddnSending => EddnShare;

    /// <summary>The EDDN feed should be connected now.</summary>
    public bool EddnListening => EddnReceive && !EddnPaused;

    /// <summary>Anything at all leaves this computer with the commander's data.</summary>
    public bool AnyUpload => EddnSending || EdsmSync is not null || InaraSync is not null || EdAstro;

    public bool IsReady(ServiceId id) => State(id).IsReady;

    /// <summary>Whether a service may run, and what to tell the user about it.</summary>
    public ServiceState State(ServiceId id) => id switch
    {
        ServiceId.Eddn => (EddnReceive, EddnShare, EddnPaused) switch
        {
            (false, false, _) => new(ServiceReadiness.Off, "Turned off"),
            (_, true, true) => new(ServiceReadiness.Ready, EddnForceTest ? "Sharing (test schemas) · live feed paused" : "Sharing · live feed paused"),
            (_, false, true) => new(ServiceReadiness.Ready, "Live feed paused"),
            (true, true, _) => new(ServiceReadiness.Ready, EddnForceTest ? "Receiving and sharing (test schemas)" : "Receiving and sharing"),
            (true, false, _) => new(ServiceReadiness.Ready, "Receiving the live feed"),
            (false, true, _) => new(ServiceReadiness.Ready, EddnForceTest ? "Sharing (test schemas)" : "Sharing your data"),
        },
        ServiceId.Edsm => EdsmSyncWanted switch
        {
            true when EdsmSync is not null => new(ServiceReadiness.Ready, $"Syncing as CMDR {EdsmSync.CommanderName}"),
            true => new(ServiceReadiness.NeedsSetup, "Needs your EDSM commander name and API key"),
            false when EdsmLookups => new(ServiceReadiness.Ready, "Lookups only, no sync"),
            _ => new(ServiceReadiness.Off, "Turned off"),
        },
        ServiceId.Inara => InaraSyncWanted switch
        {
            true when InaraSync is not null => new(ServiceReadiness.Ready, "Sends your profile when you quit the game"),
            true => new(ServiceReadiness.NeedsSetup, "Needs your Inara API key"),
            _ => new(ServiceReadiness.Off, "Turned off"),
        },
        ServiceId.EdAstro => EdAstro
            ? new(ServiceReadiness.Ready, "Sending the events EDAstro asks for")
            : new(ServiceReadiness.Off, "Turned off"),
        ServiceId.Spansh => SpanshLookups
            ? new(ServiceReadiness.Ready, "Routes and lookups")
            : new(ServiceReadiness.Off, "Turned off"),
        _ => new(ServiceReadiness.Off, "Unknown service"),
    };
}
