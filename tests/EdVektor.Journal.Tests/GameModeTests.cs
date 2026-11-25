using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class GameModeTests
{
    private const uint Ship = 1u << 24, Docked = 1u << 0, Landed = 1u << 1, Supercruise = 1u << 4, LatLong = 1u << 21;
    private const uint OnFoot = 1u << 0, InHangar = 1u << 13, OnPlanet = 1u << 4;

    private static GameMode Mode(uint flags, uint flags2 = 0, int focus = 0, bool menu = false) =>
        GameModes.From(new StatusFlags(flags, flags2, focus), menu);

    [Fact]
    public void Where_the_ship_is()
    {
        Assert.Equal(GameMode.Space, Mode(Ship));
        Assert.Equal(GameMode.Supercruise, Mode(Ship | Supercruise));
        Assert.Equal(GameMode.Planet, Mode(Ship | Supercruise | LatLong));
        Assert.Equal(GameMode.Planet, Mode(Ship | Landed | LatLong));
        Assert.Equal(GameMode.Planet, Mode(0, OnFoot | OnPlanet));
        Assert.Equal(GameMode.Docked, Mode(Ship | Docked));
        Assert.Equal(GameMode.Docked, Mode(0, OnFoot | InHangar));
    }

    [Fact]
    public void An_open_screen_wins_over_where_the_ship_is()
    {
        Assert.Equal(GameMode.StationMenu, Mode(Ship | Docked, focus: 5));
        Assert.Equal(GameMode.GalaxyMap, Mode(Ship | Supercruise, focus: 6));
        Assert.Equal(GameMode.SystemMap, Mode(Ship | Supercruise, focus: 8));
        Assert.Equal(GameMode.Fss, Mode(Ship | Supercruise, focus: 9));
        Assert.Equal(GameMode.Dss, Mode(Ship | LatLong, focus: 10));
        Assert.Equal(GameMode.LeftPanel, Mode(Ship, focus: 2));
        Assert.Equal(GameMode.RightPanel, Mode(Ship, focus: 1));
    }

    [Fact]
    public void The_main_menu()
    {
        Assert.Equal(GameMode.MainMenu, Mode(0));
        Assert.Equal(GameMode.MainMenu, Mode(Ship | Supercruise, menu: true));
    }

    [Fact]
    public void The_journal_says_when_the_game_is_in_its_main_menu()
    {
        var t = new CommanderTracker();
        void Feed(string json)
        {
            using var doc = JsonDocument.Parse(json);
            t.Observe(doc.RootElement.GetProperty("event").GetString()!, doc.RootElement.GetProperty("timestamp").GetDateTimeOffset(), doc.RootElement);
        }
        Feed("""{ "timestamp":"2026-11-25T12:00:00Z", "event":"Music", "MusicTrack":"MainMenu" }""");
        Assert.True(t.Snapshot.InMainMenu);
        Feed("""{ "timestamp":"2026-11-25T12:01:00Z", "event":"LoadGame", "Commander":"Test", "Credits":1 }""");
        Assert.False(t.Snapshot.InMainMenu);
        Feed("""{ "timestamp":"2026-11-25T12:02:00Z", "event":"Shutdown" }""");
        Assert.True(t.Snapshot.InMainMenu);
    }

    [Fact]
    public void Reads_the_flags()
    {
        using var doc = JsonDocument.Parse("""{ "timestamp":"2026-11-25T12:00:00Z", "event":"Status", "Flags":16777232, "Flags2":0, "GuiFocus":9 }""");
        Assert.Equal(new StatusFlags(16777232, 0, 9), GameModes.Parse(doc.RootElement));
        Assert.Equal(GameMode.Fss, GameModes.From(GameModes.Parse(doc.RootElement), false));
    }
}
