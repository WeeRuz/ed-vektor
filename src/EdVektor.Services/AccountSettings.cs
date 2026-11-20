namespace EdVektor.Services;

/// <summary>
/// What the user chose in Accounts &amp; sync, as saved in settings.json. Keys and tokens are kept sealed
/// (<see cref="SecretBox"/>), never as plain text. Nothing is uploaded until the user switches a service on;
/// only the read-only services (the EDDN feed, EDSM and Spansh lookups) start on.
/// </summary>
public sealed class AccountSettings
{
    public EddnSettings Eddn { get; set; } = new();
    public EdsmSettings Edsm { get; set; } = new();
    public InaraSettings Inara { get; set; } = new();
    public EdAstroSettings EdAstro { get; set; } = new();
    public SpanshSettings Spansh { get; set; } = new();
    public CapiSettings Capi { get; set; } = new();

    /// <summary>Fills in parts a hand-edited settings file set to null. Returns this.</summary>
    public AccountSettings Normalize()
    {
        Eddn ??= new();
        Edsm ??= new();
        Inara ??= new();
        EdAstro ??= new();
        Spansh ??= new();
        Capi ??= new();
        Edsm.CommanderName ??= "";
        Edsm.ApiKey ??= "";
        Inara.ApiKey ??= "";
        Capi.ClientId ??= "";
        Capi.RefreshToken ??= "";
        return this;
    }
}

public sealed class EddnSettings
{
    /// <summary>Receive the live feed (every commander's market, outfitting and system data).</summary>
    public bool Receive { get; set; } = true;
    /// <summary>Share my market, outfitting, shipyard and exploration data (no credits, cargo or name).</summary>
    public bool Share { get; set; }
    /// <summary>Paused from the status bar: nothing is sent or received until resumed.</summary>
    public bool Paused { get; set; }
    /// <summary>Send to EDDN's /test schemas only (always the case for test builds and the game's beta).</summary>
    public bool TestMode { get; set; }
}

public sealed class EdsmSettings
{
    /// <summary>Send journal events to EDSM (needs the commander name and API key).</summary>
    public bool Sync { get; set; }
    /// <summary>The commander name as registered on EDSM (can differ from the name in the game).</summary>
    public string CommanderName { get; set; } = "";
    /// <summary>Sealed API key (https://www.edsm.net/en/settings/api).</summary>
    public string ApiKey { get; set; } = "";
    /// <summary>Look systems and bodies up on EDSM (public, no key).</summary>
    public bool Lookups { get; set; } = true;
}

public sealed class InaraSettings
{
    /// <summary>Keep the commander profile on Inara up to date (needs the API key).</summary>
    public bool Sync { get; set; }
    /// <summary>Sealed personal API key (https://inara.cz/elite/cmdr-settings-api/).</summary>
    public string ApiKey { get; set; } = "";
    /// <summary>Sent as isBeingDeveloped: Inara then ignores shared data such as community goal progress.</summary>
    public bool DeveloperMode { get; set; } = true;
}

public sealed class EdAstroSettings
{
    /// <summary>Send the few events EDAstro asks for (carrier jumps and stats, docking, organic scans).</summary>
    public bool Send { get; set; }
}

public sealed class SpanshSettings
{
    /// <summary>Use Spansh for routes and system/station lookups (public, no account).</summary>
    public bool Lookups { get; set; } = true;
}

public sealed class CapiSettings
{
    /// <summary>Fetch Companion API data while signed in.</summary>
    public bool Enabled { get; set; }
    /// <summary>The app's client ID from Frontier's developer portal (not a secret; PKCE sign-in).</summary>
    public string ClientId { get; set; } = "";
    /// <summary>Sealed refresh token from the last Frontier sign-in (lasts about 25 days).</summary>
    public string RefreshToken { get; set; } = "";
    /// <summary>The commander the token belongs to, as Frontier names them (shown in the UI).</summary>
    public string? SignedInAs { get; set; }
}
