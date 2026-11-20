using System.Text.Json.Nodes;

namespace EdVektor.Services;

/// <summary>
/// Where the commander is and what game they run, at one journal event. The services need it alongside
/// each event: EDSM's transient fields, EDDN's header and location checks.
/// </summary>
public sealed record GameContext
{
    public static readonly GameContext Empty = new();

    /// <summary>The commander in the game (LoadGame / Commander).</summary>
    public string? Commander { get; init; }
    public string? Fid { get; init; }

    /// <summary>Fileheader (then LoadGame) gameversion, e.g. "4.4.1.1".</summary>
    public string GameVersion { get; init; } = "";
    /// <summary>Fileheader/LoadGame build, byte for byte (live builds end with a space).</summary>
    public string GameBuild { get; init; } = "";

    /// <summary>From LoadGame only; null when the game has not said.</summary>
    public bool? Horizons { get; init; }
    public bool? Odyssey { get; init; }

    public string? SystemName { get; init; }
    public long? SystemAddress { get; init; }
    public double[]? StarPos { get; init; }

    public long? MarketId { get; init; }
    public string? StationName { get; init; }
    public long? ShipId { get; init; }

    /// <summary>Crew in another commander's ship: nothing is sent while so.</summary>
    public bool InOthersCrew { get; init; }

    /// <summary>In CQC (Proving Ground): nothing is sent.</summary>
    public bool InCqc { get; init; }

    /// <summary>An alpha or beta client: EDDN test schemas only, EDSM not at all.</summary>
    public bool IsBeta => GameVersion.Contains("beta", StringComparison.OrdinalIgnoreCase)
                          || GameVersion.Contains("alpha", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Live galaxy (game 4.0 and later), as opposed to Legacy (3.8).</summary>
    public bool IsLiveGalaxy => Version.TryParse(new string(GameVersion.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.'), out var v) && v.Major >= 4;

    /// <summary>The commander, the game and a location are all known, and they are flying their own ship.</summary>
    public bool CanShare => Commander is { Length: > 0 } && GameVersion.Length > 0 && !InOthersCrew && !InCqc;
}

/// <summary>Builds <see cref="GameContext"/> from the journal, one event at a time.</summary>
public sealed class GameContextTracker
{
    public GameContext Current { get; private set; } = GameContext.Empty;

    public void Reset() => Current = GameContext.Empty;

    public GameContext Apply(string eventName, JsonObject e)
    {
        var c = Current;
        switch (eventName)
        {
            case "Fileheader":
                c = GameContext.Empty with
                {
                    GameVersion = Str(e, "gameversion") ?? "",
                    GameBuild = Str(e, "build") ?? "",
                };
                break;

            case "LoadGame":
                c = ClearLocation(c) with
                {
                    Commander = Str(e, "Commander") ?? c.Commander,
                    Fid = Str(e, "FID") ?? c.Fid,
                    Horizons = Bool(e, "Horizons"),
                    Odyssey = Bool(e, "Odyssey"),
                    GameVersion = Str(e, "gameversion") ?? c.GameVersion,
                    GameBuild = Str(e, "build") ?? c.GameBuild,
                    ShipId = Long(e, "ShipID") ?? c.ShipId,
                    InOthersCrew = false,
                };
                break;

            case "Commander":
                c = c with { Commander = Str(e, "Name") ?? c.Commander, Fid = Str(e, "FID") ?? c.Fid };
                break;

            case "Location":
            case "FSDJump":
            case "CarrierJump":
            {
                var system = Str(e, "StarSystem");
                var cqc = system is "ProvingGround" or "CQC";
                c = c with
                {
                    InCqc = cqc,
                    SystemName = cqc ? null : system,
                    SystemAddress = cqc ? null : Long(e, "SystemAddress"),
                    StarPos = cqc ? null : StarPos(e),
                };
                var docked = eventName != "FSDJump" && Bool(e, "Docked") == true;
                c = docked
                    ? c with { MarketId = Long(e, "MarketID"), StationName = Str(e, "StationName") }
                    : c with { MarketId = null, StationName = null };
                break;
            }

            case "Docked":
            {
                var address = Long(e, "SystemAddress");
                if (address is not null && address != c.SystemAddress)
                    c = c with { SystemAddress = address, SystemName = Str(e, "StarSystem"), StarPos = null };
                c = c with { MarketId = Long(e, "MarketID"), StationName = Str(e, "StationName") };
                break;
            }

            case "Undocked":
                c = c with { MarketId = null, StationName = null };
                break;

            case "Loadout":
            case "SetUserShipName":
            case "ShipyardSwap":
                c = c with { ShipId = Long(e, "ShipID") ?? c.ShipId };
                break;

            case "ShipyardBuy":
                c = c with { ShipId = null };
                break;

            case "JoinACrew":
                c = ClearLocation(c) with { InOthersCrew = true };
                break;

            case "QuitACrew":
                c = ClearLocation(c) with { InOthersCrew = false };
                break;
        }
        return Current = c;
    }

    private static GameContext ClearLocation(GameContext c) =>
        c with { SystemName = null, SystemAddress = null, StarPos = null, MarketId = null, StationName = null };

    private static string? Str(JsonObject e, string key) =>
        e[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool? Bool(JsonObject e, string key) =>
        e[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    private static long? Long(JsonObject e, string key) =>
        e[key] is JsonValue v && v.TryGetValue<long>(out var l) ? l : null;

    private static double[]? StarPos(JsonObject e)
    {
        if (e["StarPos"] is not JsonArray { Count: 3 } a) return null;
        var pos = new double[3];
        for (var i = 0; i < 3; i++)
        {
            if (a[i] is not JsonValue v || !v.TryGetValue<double>(out pos[i])) return null;
        }
        return pos;
    }
}

/// <summary>One live journal event, parsed, with the game state right after it.</summary>
/// <param name="Name">The event name.</param>
/// <param name="Data">The event's JSON. Shared between clients: copy it before changing anything.</param>
/// <param name="Context">The game state after the event.</param>
/// <param name="Folder">The journal folder (companion files such as Cargo.json are there).</param>
/// <param name="Mark">Where the event is in the journal, so a client can remember how far it got.</param>
public sealed record LiveEvent(string Name, DateTimeOffset Timestamp, JsonObject Data, GameContext Context, string Folder, JournalMark? Mark = null);

/// <summary>A place in the journal: a line in a file, with its time (used when the file is gone).</summary>
public sealed record JournalMark(string? File, long Offset, DateTimeOffset Timestamp)
{
    /// <summary>The line is after this mark.</summary>
    public bool IsBefore(string file, long offset, DateTimeOffset timestamp) =>
        File is not null && string.Equals(Path.GetFileName(File), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)
            ? offset > Offset
            : timestamp > Timestamp;
}
