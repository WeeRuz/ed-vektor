using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>
/// Where the commander is in the game right now: a screen that is open (a map, a panel, the FSS) wins over where the
/// ship is. From Status.json (its flags and GuiFocus) and the journal (the main menu). The overlays use it to show
/// only where they are of use (System › HUD overlays › Contextual settings).
/// </summary>
public enum GameMode
{
    /// <summary>The game's main menu.</summary>
    MainMenu,
    /// <summary>Docked, or on foot in a station, a hangar or a settlement's social space.</summary>
    Docked,
    /// <summary>The station's services menu.</summary>
    StationMenu,
    /// <summary>Flying in normal space, away from a planet.</summary>
    Space,
    Supercruise,
    /// <summary>Near a planet: orbital cruise or below, landed, in the SRV or on foot on it.</summary>
    Planet,
    GalaxyMap,
    /// <summary>The system map (and the orrery).</summary>
    SystemMap,
    /// <summary>The Full Spectrum Scanner.</summary>
    Fss,
    /// <summary>The Detailed Surface Scanner (mapping a body with probes).</summary>
    Dss,
    Codex,
    /// <summary>The navigation panel on the left.</summary>
    LeftPanel,
    /// <summary>The systems panel on the right.</summary>
    RightPanel,
    /// <summary>The comms panel at the top.</summary>
    CommsPanel,
    /// <summary>The role panel at the bottom.</summary>
    RolePanel,
}

/// <summary>The raw state in Status.json that <see cref="GameModes.From"/> reads.</summary>
public sealed record StatusFlags(uint Flags, uint Flags2, int GuiFocus);

public static class GameModes
{
    public static readonly IReadOnlyList<GameMode> All = Enum.GetValues<GameMode>();

    public static string Label(GameMode m) => m switch
    {
        GameMode.MainMenu => "Main menu",
        GameMode.Docked => "Docked",
        GameMode.StationMenu => "Station menu",
        GameMode.Space => "Normal space",
        GameMode.Supercruise => "Supercruise",
        GameMode.Planet => "At a planet",
        GameMode.GalaxyMap => "Galaxy map",
        GameMode.SystemMap => "System map",
        GameMode.Fss => "FSS",
        GameMode.Dss => "Surface scan",
        GameMode.Codex => "Codex",
        GameMode.LeftPanel => "Left panel",
        GameMode.RightPanel => "Right panel",
        GameMode.CommsPanel => "Comms panel",
        GameMode.RolePanel => "Role panel",
        _ => m.ToString(),
    };

    // Status.json Flags
    private const uint Docked = 1u << 0, Landed = 1u << 1, Supercruise = 1u << 4, HasLatLong = 1u << 21, InSrv = 1u << 26;
    // Status.json Flags2
    private const uint OnFootInStation = 1u << 3, OnFootOnPlanet = 1u << 4, OnFootInHangar = 1u << 13, OnFootSocialSpace = 1u << 14;

    /// <summary>
    /// The mode from Status.json; <paramref name="inMainMenu"/> from the journal (the game keeps its last flags in
    /// Status.json while in the main menu). No flags at all is the main menu too: in the game the ship, SRV or suit
    /// always sets one.
    /// </summary>
    public static GameMode From(StatusFlags s, bool inMainMenu)
    {
        if (inMainMenu || s is { Flags: 0, Flags2: 0 }) return GameMode.MainMenu;
        switch (s.GuiFocus)
        {
            case 1: return GameMode.RightPanel;
            case 2: return GameMode.LeftPanel;
            case 3: return GameMode.CommsPanel;
            case 4: return GameMode.RolePanel;
            case 5: return GameMode.StationMenu;
            case 6: return GameMode.GalaxyMap;
            case 7 or 8: return GameMode.SystemMap;
            case 9: return GameMode.Fss;
            case 10: return GameMode.Dss;
            case 11: return GameMode.Codex;
        }
        bool Has(uint f) => (s.Flags & f) != 0;
        bool Has2(uint f) => (s.Flags2 & f) != 0;
        if (Has(Docked) || Has2(OnFootInStation) || Has2(OnFootInHangar) || Has2(OnFootSocialSpace)) return GameMode.Docked;
        if (Has(Supercruise) && !Has(HasLatLong)) return GameMode.Supercruise;
        if (Has(HasLatLong) || Has(Landed) || Has(InSrv) || Has2(OnFootOnPlanet)) return GameMode.Planet;
        return Has(Supercruise) ? GameMode.Supercruise : GameMode.Space;
    }

    /// <summary>Flags, Flags2 and GuiFocus from Status.json in <paramref name="folder"/>; null if missing or unreadable.</summary>
    public static StatusFlags? Read(string folder)
    {
        var path = Path.Combine(folder, "Status.json");
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = JournalFiles.OpenShared(path);
            using var doc = JsonDocument.Parse(fs);
            return Parse(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static StatusFlags Parse(JsonElement root)
    {
        static long Num(JsonElement r, string name) =>
            r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
        return new StatusFlags((uint)Num(root, "Flags"), (uint)Num(root, "Flags2"), (int)Num(root, "GuiFocus"));
    }
}
