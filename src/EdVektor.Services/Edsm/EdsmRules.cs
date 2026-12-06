using System.Text.Json;
using System.Text.Json.Nodes;

namespace EdVektor.Services.Edsm;

/// <summary>What an EDSM journal response means for the batch that was sent.</summary>
public enum EdsmOutcome
{
    /// <summary>Processed (1xx), or kept by EDSM for later (5xx): the batch is done.</summary>
    Done,
    /// <summary>Commander name or API key wrong (201–203): stop until the settings change.</summary>
    BadCredentials,
    /// <summary>The software is unknown or blocked (204/205): stop until the settings change.</summary>
    SoftwareRejected,
    /// <summary>The batch itself is not acceptable (206–208): drop it.</summary>
    BadBatch,
    /// <summary>Too many requests: wait.</summary>
    RateLimited,
    /// <summary>Server or network trouble: keep the batch and try again later.</summary>
    Retry,
}

/// <summary>EDSM's rules for the journal API (see Elite Nexus' docs/research/edsm.md, §2).</summary>
public static class EdsmRules
{
    /// <summary>
    /// The events EDSM does not want, as its discard endpoint listed them on 2026-10-12. Used until the live list
    /// has been fetched, and when EDSM cannot be reached.
    /// </summary>
    public static readonly IReadOnlySet<string> DefaultDiscard = new HashSet<string>
    {
        "AfmuRepairs", "AppliedToSquadron", "ApproachBody", "AsteroidCracked", "BookDropship", "Bounty", "CancelDropship",
        "CapShipBond", "CargoTransfer", "CarrierBankTransfer", "CarrierBuy", "CarrierCrewServices", "CarrierDecommission",
        "CarrierDepositFuel", "CarrierDockingPermission", "CarrierFinance", "CarrierJumpCancelled", "CarrierJumpRequest",
        "CarrierModulePack", "CarrierNameChange", "CarrierStats", "CarrierTradeOrder", "ChangeCrewRole", "ClearSavedGame",
        "CockpitBreached", "CollectItems", "ColonisationConstructionDepot", "ColonisationContribution", "Commander",
        "Continued", "Coriolis", "CreateSuitLoadout", "CrewAssign", "CrewFire", "CrewLaunchFighter", "CrewMemberJoins",
        "CrewMemberQuits", "CrewMemberRoleChange", "CrimeVictim", "DatalinkScan", "DatalinkVoucher", "DataScanned",
        "DisbandedSquadron", "DiscoveryScan", "Disembark", "DockFighter", "DockingCancelled", "DockingDenied",
        "DockingGranted", "DockingRequested", "DockingTimeout", "DockSRV", "DropItems", "DropshipDeploy",
        "EDDCommodityPrices", "EDDItemSet", "EDShipyard", "Embark", "EndCrewSession", "EngineerApply",
        "EngineerLegacyConvert", "EscapeInterdiction", "FactionKillBond", "FighterDestroyed", "FighterRebuilt",
        "Fileheader", "FSSBodySignals", "FSSSignalDiscovered", "FuelScoop", "HeatDamage", "HeatWarning", "HullDamage",
        "InvitedToSquadron", "JetConeBoost", "JetConeDamage", "JoinedSquadron", "KickCrewMember", "LaunchDrone",
        "LaunchFighter", "LaunchSRV", "LeaveBody", "LeftSquadron", "Liftoff", "LoadoutEquipModule", "Market",
        "MassModuleStore", "MaterialDiscovered", "ModuleArrived", "ModuleInfo", "ModuleStore", "ModuleSwap", "Music",
        "NavBeaconScan", "NavRoute", "NavRouteClear", "NewCommander", "NpcCrewRank", "Outfitting", "Passengers",
        "PowerplayMerits", "PowerplayVote", "PowerplayVoucher", "ProspectedAsteroid", "PVPKill", "RebootRepair",
        "ReceiveText", "RepairDrone", "ReservoirReplenished", "SAASignalsFound", "ScanBaryCentre", "Scanned",
        "ScanOrganic", "Screenshot", "SendText", "SharedBookmarkToSquadron", "ShieldState", "ShipArrived",
        "ShipTargeted", "Shipyard", "ShipyardNew", "ShutDown", "Shutdown", "SquadronCreated", "SquadronStartup",
        "SRVDestroyed", "StartJump", "Status", "StoredModules", "SuitLoadout", "SupercruiseDestinationDrop",
        "SupercruiseEntry", "SupercruiseExit", "SwitchSuitLoadout", "SystemsShutdown", "Touchdown", "UnderAttack",
        "VehicleSwitch", "WingAdd", "WingInvite", "WingJoin", "WingLeave",
    };

    /// <summary>Events after which the batch goes out at once (the commander moved, or the session changed).</summary>
    public static readonly IReadOnlySet<string> Urgent = new HashSet<string>
        { "FSDJump", "CarrierJump", "Location", "Docked", "LoadGame", "Shutdown", "Died" };

    /// <summary>EDSM does not want it (Docked is always sent, as other tools do).</summary>
    public static bool IsDiscarded(IReadOnlySet<string> discard, string name) => name != "Docked" && discard.Contains(name);

    /// <summary>The event with EDSM's six transient fields (null when unknown).</summary>
    public static JsonObject WithTransientFields(JsonObject e, GameContext c)
    {
        var o = JsonTools.Copy(e);
        o["_systemAddress"] = c.SystemAddress;
        o["_systemName"] = c.SystemName;
        o["_systemCoordinates"] = c.StarPos is { } p ? JsonTools.Pos(p) : null;
        o["_marketId"] = c.MarketId;
        o["_stationName"] = c.StationName;
        o["_shipId"] = c.ShipId;
        return o;
    }

    /// <summary>
    /// The companion file that holds the full content of a short journal event (Cargo, ShipLocker...), as
    /// other tools send it, so EDSM gets the whole inventory. Null when the event already is complete.
    /// </summary>
    public static string? CompanionFile(string name, JsonObject e) => name switch
    {
        "Cargo" when JsonTools.Str(e, "Vessel") == "Ship" && e["Inventory"] is null => "Cargo.json",
        "ShipLocker" when e["Items"] is null => "ShipLocker.json",
        "Backpack" when e["Items"] is null => "Backpack.json",
        "FCMaterials" when e["Items"] is null => "FCMaterials.json",
        _ => null,
    };

    /// <summary>Reads the companion file; only used when it was written for this very event (same timestamp).</summary>
    public static JsonObject? ReadCompanion(string folder, string file, JsonObject e)
    {
        try
        {
            var path = Path.Combine(folder, file);
            if (!File.Exists(path)) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var o = JsonNode.Parse(fs) as JsonObject;
            return o is not null && JsonTools.Str(o, "timestamp") == JsonTools.Str(e, "timestamp") ? o : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads EDSM's answer to a journal POST.</summary>
    public static (EdsmOutcome Outcome, string Message) Classify(int status, string body)
    {
        if (status == 429) return (EdsmOutcome.RateLimited, "EDSM: too many requests");
        if (status is < 200 or >= 300) return (EdsmOutcome.Retry, $"EDSM answered HTTP {status}");
        int msgnum;
        string msg;
        try
        {
            var o = JsonNode.Parse(body) as JsonObject;
            msgnum = (int)(JsonTools.Long(o!, "msgnum") ?? 0);
            msg = JsonTools.Str(o!, "msg") ?? "";
        }
        catch (Exception ex) when (ex is JsonException or NullReferenceException)
        {
            return (EdsmOutcome.Retry, "EDSM sent an answer that could not be read");
        }
        var text = $"EDSM {msgnum}: {msg}";
        return msgnum switch
        {
            >= 100 and < 200 or >= 500 and < 600 => (EdsmOutcome.Done, text),
            >= 201 and <= 203 => (EdsmOutcome.BadCredentials, text),
            204 or 205 => (EdsmOutcome.SoftwareRejected, text),
            >= 206 and <= 208 => (EdsmOutcome.BadBatch, text),
            429 => (EdsmOutcome.RateLimited, text),
            _ => (EdsmOutcome.Retry, text),
        };
    }

    /// <summary>
    /// One log line for a journal upload: "POST api-journal-v1 · 3 events (FSDJump, Scan ×2) · HTTP 200 · EDSM 100 OK ·
    /// per event: 2× 100 OK, 1× 101 Message already stored".
    /// </summary>
    public static string Summary(IReadOnlyList<string> eventNames, int status, string body)
    {
        var names = string.Join(", ", eventNames.GroupBy(n => n).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key));
        var line = $"POST api-journal-v1 · {eventNames.Count} event{(eventNames.Count == 1 ? "" : "s")} ({names}) · HTTP {status}";
        try
        {
            if (JsonNode.Parse(body) is not JsonObject o) return line;
            line += $" · EDSM {JsonTools.Long(o, "msgnum") ?? 0} {JsonTools.Str(o, "msg") ?? ""}".TrimEnd();
            if (o["events"] is JsonArray events && events.Count > 0)
            {
                var each = events.OfType<JsonObject>()
                    .Select(e => $"{JsonTools.Long(e, "msgnum") ?? 0} {JsonTools.Str(e, "msg") ?? ""}".TrimEnd())
                    .GroupBy(t => t).Select(g => $"{g.Count()}× {g.Key}");
                line += " · per event: " + string.Join(", ", each);
            }
        }
        catch (JsonException) { }
        return line;
    }

    /// <summary>The upload as the log shows it, with the API key masked.</summary>
    public static string RequestText(IEnumerable<KeyValuePair<string, string>> fields) =>
        $"POST {ServiceEndpoints.Edsm.Journal}\n" + string.Join("\n", fields.Select(f => $"{f.Key}={(f.Key == "apiKey" ? Mask(f.Value) : f.Value)}"));

    /// <summary>Never shown, not even in part: the log can be copied into a bug report.</summary>
    public static string Mask(string key) => key.Length == 0 ? "(none)" : "•••••••• (hidden)";

    /// <summary>X-Rate-Limit-Remaining/Reset: how long to wait when the budget is used up (reset is an epoch or seconds).</summary>
    public static TimeSpan? RateLimitWait(int? remaining, long? reset, DateTimeOffset now, bool limited)
    {
        if (!limited && (remaining is null || remaining > 1)) return null;
        var r = reset ?? 60;
        var seconds = r > 1_000_000_000 ? r - now.ToUnixTimeSeconds() : r;
        return TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 3600));
    }
}
