namespace EdVektor.Services;

/// <summary>Where the services live. Checked against Elite Nexus and the services' own documentation.</summary>
public static class ServiceEndpoints
{
    public static class Eddn
    {
        /// <summary>Upload gateway (HTTPS POST, port 4430; the trailing slash is required).</summary>
        public const string Upload = "https://eddn.edcd.io:4430/upload/";
        /// <summary>The relay: a ZeroMQ SUB socket, zlib-compressed JSON messages.</summary>
        public const string Relay = "tcp://eddn.edcd.io:9500";
        /// <summary>Schema refs are this + "journal/1", "commodity/3"... with "/test" appended in test mode.</summary>
        public const string SchemaBase = "https://eddn.edcd.io/schemas/";
    }

    public static class Edsm
    {
        public const string Journal = "https://www.edsm.net/api-journal-v1";
        /// <summary>The events EDSM does not want (fetch once per session, then filter).</summary>
        public const string Discard = "https://www.edsm.net/api-journal-v1/discard";
        public const string Systems = "https://www.edsm.net/api-v1/systems";
        public const string Bodies = "https://www.edsm.net/api-system-v1/bodies";
        public const string ApiKeyPage = "https://www.edsm.net/en/settings/api";
    }

    public static class Inara
    {
        /// <summary>One POST with a header and a batch of events; about two requests a minute at most.</summary>
        public const string Api = "https://inara.cz/inapi/v1/";
        public const string ApiKeyPage = "https://inara.cz/elite/cmdr-settings-api/";
    }

    public static class EdAstro
    {
        /// <summary>GET: which events EDAstro accepts right now.</summary>
        public const string Accepting = "https://edastro.com/api/accepting";
        public const string Journal = "https://edastro.com/api/journal";
    }

    public static class Spansh
    {
        public const string Api = "https://spansh.co.uk/api";
        /// <summary>POST {"filters": {...}, "sort": [], "size": n, "page": 0}; answers {"results": [...], "count": n}.</summary>
        public const string SystemSearch = "https://spansh.co.uk/api/systems/search";
        /// <summary>Bodies search, the same shape as <see cref="SystemSearch"/>; at most 500 results a page.</summary>
        public const string BodySearch = "https://spansh.co.uk/api/bodies/search";
        /// <summary>Stations search, the same shape; each station comes with its market.</summary>
        public const string StationSearch = "https://spansh.co.uk/api/stations/search";
        /// <summary>Exobiology planner (bodies with species on record): POST a form, get a job, like the others.</summary>
        public const string ExobiologyRoute = "https://spansh.co.uk/api/exobiology/route";
        /// <summary>Galaxy ("exact") plotter: POST a form, get a job; then GET <see cref="Results"/>/{job} until it is done.</summary>
        public const string GalaxyRoute = "https://spansh.co.uk/api/generic/route";
        /// <summary>Neutron plotter: POST a form, get a job, like the galaxy plotter.</summary>
        public const string NeutronRoute = "https://spansh.co.uk/api/route";
        /// <summary>Fleet carrier plotter: POST a form, get a job, like the others.</summary>
        public const string CarrierRoute = "https://spansh.co.uk/api/fleetcarrier/route";
        /// <summary>Road to Riches (valuable bodies to scan): POST a form, get a job, like the others.</summary>
        public const string RichesRoute = "https://spansh.co.uk/api/riches/route";
        /// <summary>Colonisation plotter (a chain of systems in colonisation range to a target): POST a form, get a job, like the others.</summary>
        public const string ColonisationRoute = "https://spansh.co.uk/api/colonisation/route";
        public const string Results = "https://spansh.co.uk/api/results";
        /// <summary>The nearest system Spansh knows to a point: GET ?x=&amp;y=&amp;z=; answers {"system": {name, id64, x, y, z, distance}}.</summary>
        public const string Nearest = "https://spansh.co.uk/api/nearest";
        /// <summary>System name suggestions: GET ?q=prefix.</summary>
        public const string SystemNames = "https://spansh.co.uk/api/systems/field_values/system_names";
        public const string Site = "https://spansh.co.uk/";
    }

    /// <summary>Frontier's Companion API. Not used yet (left out for now; kept here for when it is added).</summary>
    public static class Capi
    {
        /// <summary>OAuth2 with PKCE: authorize in the browser, then token exchange.</summary>
        public const string Auth = "https://auth.frontierstore.net/auth";
        public const string Token = "https://auth.frontierstore.net/token";
        public const string Decode = "https://auth.frontierstore.net/decode";
        /// <summary>Live galaxy; /profile, /market, /shipyard, /fleetcarrier, /journal...</summary>
        public const string Live = "https://companion.orerve.net";
        public const string Legacy = "https://legacy-companion.orerve.net";
        public const string DeveloperPortal = "https://user.frontierstore.net/";
    }
}
