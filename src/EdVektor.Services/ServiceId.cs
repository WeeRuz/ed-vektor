namespace EdVektor.Services;

/// <summary>The outside services the app can talk to.</summary>
public enum ServiceId
{
    /// <summary>Elite Dangerous Data Network: the shared live feed of market, outfitting and exploration data.</summary>
    Eddn,
    /// <summary>EDSM: star map and flight log, synced from the journal with the commander's API key.</summary>
    Edsm,
    /// <summary>Inara: commander profile (credits, ranks, ship, materials...), synced with the commander's API key.</summary>
    Inara,
    /// <summary>EDAstro: galaxy maps and statistics from a few journal events. No account.</summary>
    EdAstro,
    /// <summary>Spansh: route plotters and system/station lookups. Read only, no account.</summary>
    Spansh,
    /// <summary>Frontier's Companion API (cAPI): fleet carrier, market and shipyard data, signed in with Frontier.</summary>
    Capi,
}
