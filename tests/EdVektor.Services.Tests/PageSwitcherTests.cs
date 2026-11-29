using EdVektor.Journal;
using EdVektor.Services.Contextuals;

namespace EdVektor.Services.Tests;

public class PageSwitcherTests
{
    private static readonly DateTime T0 = new(2026, 11, 27, 20, 0, 0, DateTimeKind.Utc);
    private static readonly PageRef Logbook = new("Logbook");
    private static readonly PageRef Exploration = new("Exploration", "current");

    private static (ContextualSettings Settings, PageSwitcher Switcher) Make()
    {
        var s = new ContextualSettings().Normalize();
        return (s, new PageSwitcher(s));
    }

    [Fact]
    public void Every_game_view_gets_one_rule_in_order()
    {
        var s = new ContextualSettings
        {
            Pages = [new PageRule { Mode = "Fss", On = false, Section = "Logbook" }, new PageRule { Mode = "Nope" }, new PageRule { Mode = "Fss" }],
        }.Normalize();
        Assert.Equal([.. GameModes.All.Select(m => m.ToString()), ContextualSettings.GameClosed], s.Pages.Select(p => p.Mode));
        Assert.Equal("Logbook", s.Rule(GameMode.Fss).Section);
        Assert.False(s.Rule(GameMode.Fss).On);
    }

    [Fact]
    public void Switches_at_once_on_the_change()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.Fss, Logbook, T0);
        Assert.Equal(Exploration, sw.Tick(Logbook, T0, usingApp: false)?.To);
        Assert.False(sw.IsPending);
        // Only the change switches: the view staying the same does nothing more.
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(5), usingApp: false));
    }

    [Fact]
    public void A_map_switches_at_once_too()
    {
        var (s, sw) = Make();
        s.Rule(GameMode.GalaxyMap).On = true;
        sw.OnMode(GameMode.GalaxyMap, Logbook, T0);
        Assert.Equal(new PageRef("Navigation", "galaxy"), sw.Tick(Logbook, T0, false)?.To);
    }

    [Fact]
    public void A_view_without_a_ticked_rule_does_nothing()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.Supercruise, Logbook, T0); // filled in but not ticked
        Assert.Null(sw.Tick(Logbook, T0, usingApp: false));
    }

    [Fact]
    public void Waits_while_you_use_the_app_and_switches_when_you_stop()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.Fss, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(3), usingApp: true));
        Assert.True(sw.IsPending);
        Assert.Equal(Exploration, sw.Tick(Logbook, T0.AddSeconds(9), usingApp: false)?.To);
    }

    [Fact]
    public void Using_the_app_is_ignored_when_holding_is_off()
    {
        var (s, sw) = Make();
        s.HoldWhileUsing = false;
        sw.OnMode(GameMode.Fss, Logbook, T0);
        Assert.NotNull(sw.Tick(Logbook, T0, usingApp: true));
    }

    [Fact]
    public void A_page_you_open_yourself_while_it_waits_wins()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.Fss, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0, usingApp: true));
        Assert.Null(sw.Tick(new PageRef("Market", "cargo"), T0.AddSeconds(3), usingApp: false));
        Assert.False(sw.IsPending);
    }

    [Fact]
    public void A_locked_view_does_not_switch()
    {
        var (s, sw) = Make();
        s.Locked = true;
        sw.OnMode(GameMode.Fss, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0, false));
        // Locked while a switch waits: it is dropped, not done on unlock.
        s.Locked = false;
        sw.OnMode(GameMode.Dss, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0, usingApp: true));
        s.Locked = true;
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(9), false));
        s.Locked = false;
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(10), false));
    }

    [Fact]
    public void Already_on_the_page_does_nothing_and_a_rule_without_tab_keeps_the_tab()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.Fss, Exploration, T0);
        Assert.Null(sw.Tick(Exploration, T0, usingApp: false));
        sw.OnMode(GameMode.Dss, new PageRef("Body"), T0);
        Assert.Null(sw.Tick(new PageRef("Body"), T0, usingApp: false));
    }

    [Fact]
    public void Goes_back_to_your_page_when_the_view_ends()
    {
        var (s, sw) = Make();
        s.GoBack = true;
        sw.OnMode(GameMode.Fss, Logbook, T0);
        Assert.Equal(Exploration, sw.Tick(Logbook, T0, false)?.To);
        // FSS then mapping: still back to the Logbook, not to Exploration.
        sw.OnMode(GameMode.Dss, Exploration, T0.AddSeconds(10));
        Assert.Equal(new PageRef("Body"), sw.Tick(Exploration, T0.AddSeconds(10), false)?.To);
        sw.OnMode(GameMode.Supercruise, new PageRef("Body"), T0.AddSeconds(20));
        var back = sw.Tick(new PageRef("Body"), T0.AddSeconds(20), false);
        Assert.Equal(Logbook, back?.To);
        Assert.True(back?.IsBack);
    }

    [Fact]
    public void Does_not_go_back_after_you_moved_on_yourself()
    {
        var (s, sw) = Make();
        s.GoBack = true;
        sw.OnMode(GameMode.Fss, Logbook, T0);
        sw.Tick(Logbook, T0, false);
        var mine = new PageRef("Market", "cargo");
        sw.OnMode(GameMode.Supercruise, mine, T0.AddSeconds(10));
        Assert.Null(sw.Tick(mine, T0.AddSeconds(10), false));
    }

    [Fact]
    public void The_game_closing_opens_its_page_when_ticked()
    {
        var (s, sw) = Make();
        sw.OnMode(null, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0, false)); // not ticked by default
        s.Rule(null).On = true;
        sw.OnMode(null, Logbook, T0);
        Assert.Equal(new PageRef("Dashboard", "session"), sw.Tick(Logbook, T0, false)?.To);
    }

    [Fact]
    public void Off_does_nothing()
    {
        var (s, sw) = Make();
        s.SwitchPages = false;
        sw.OnMode(GameMode.Fss, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0, false));
    }
}
