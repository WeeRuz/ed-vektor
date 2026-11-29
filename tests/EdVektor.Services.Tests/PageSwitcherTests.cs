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
        // A view that waits (the role panel; the FSS and the maps switch at once) opening Exploration.
        s.Rule(GameMode.RolePanel).On = true;
        s.Rule(GameMode.RolePanel).Section = "Exploration";
        s.Rule(GameMode.RolePanel).Tab = "current";
        return (s, new PageSwitcher(s));
    }

    [Fact]
    public void Every_game_view_gets_one_rule_in_order()
    {
        var s = new ContextualSettings
        {
            Pages = [new PageRule { Mode = "Fss", On = false, Section = "Logbook" }, new PageRule { Mode = "Nope" }, new PageRule { Mode = "Fss" }],
            WaitSeconds = 99,
        }.Normalize();
        Assert.Equal([.. GameModes.All.Select(m => m.ToString()), ContextualSettings.GameClosed], s.Pages.Select(p => p.Mode));
        Assert.Equal("Logbook", s.Rule(GameMode.Fss).Section);
        Assert.False(s.Rule(GameMode.Fss).On);
        Assert.Equal(ContextualSettings.DefaultWait, s.WaitSeconds);
    }

    [Fact]
    public void Switches_once_the_view_has_lasted_the_wait()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.RolePanel, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(1), usingApp: false));
        var go = sw.Tick(Logbook, T0.AddSeconds(2), usingApp: false);
        Assert.Equal(Exploration, go?.To);
        Assert.False(sw.IsPending);
        // Only the change switches: the view staying the same does nothing more.
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(5), usingApp: false));
    }

    [Fact]
    public void A_map_or_scanner_switches_at_once_but_a_panel_waits()
    {
        var (s, sw) = Make();
        s.Rule(GameMode.GalaxyMap).On = true;
        s.Rule(GameMode.LeftPanel).On = true;
        s.Rule(GameMode.LeftPanel).Section = "Market";
        sw.OnMode(GameMode.GalaxyMap, Logbook, T0);
        Assert.Equal(new PageRef("Navigation", "galaxy"), sw.Tick(Logbook, T0, false)?.To);
        sw.OnMode(GameMode.LeftPanel, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0, false));
        Assert.NotNull(sw.Tick(Logbook, T0.AddSeconds(2), false));
    }

    [Fact]
    public void A_view_without_a_ticked_rule_does_nothing()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.Supercruise, Logbook, T0); // filled in but not ticked
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(10), usingApp: false));
    }

    [Fact]
    public void Waits_while_you_use_the_app_and_switches_when_you_stop()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.RolePanel, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(3), usingApp: true));
        Assert.True(sw.IsPending);
        Assert.Equal(Exploration, sw.Tick(Logbook, T0.AddSeconds(9), usingApp: false)?.To);
    }

    [Fact]
    public void Using_the_app_is_ignored_when_holding_is_off()
    {
        var (s, sw) = Make();
        s.HoldWhileUsing = false;
        sw.OnMode(GameMode.RolePanel, Logbook, T0);
        Assert.NotNull(sw.Tick(Logbook, T0.AddSeconds(3), usingApp: true));
    }

    [Fact]
    public void A_page_you_open_yourself_while_it_waits_wins()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.RolePanel, Logbook, T0);
        Assert.Null(sw.Tick(new PageRef("Market", "cargo"), T0.AddSeconds(3), usingApp: false));
        Assert.False(sw.IsPending);
    }

    [Fact]
    public void A_short_view_is_replaced_by_the_next()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.RolePanel, Logbook, T0);
        sw.OnMode(GameMode.Supercruise, Logbook, T0.AddSeconds(0.5));
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(5), usingApp: false));
    }

    [Fact]
    public void Already_on_the_page_does_nothing_and_a_rule_without_tab_keeps_the_tab()
    {
        var (_, sw) = Make();
        sw.OnMode(GameMode.RolePanel, Exploration, T0);
        Assert.Null(sw.Tick(Exploration, T0.AddSeconds(3), usingApp: false));
        sw.OnMode(GameMode.Dss, new PageRef("Body"), T0);
        Assert.Null(sw.Tick(new PageRef("Body"), T0.AddSeconds(3), usingApp: false));
    }

    [Fact]
    public void Goes_back_to_your_page_when_the_view_ends()
    {
        var (s, sw) = Make();
        s.GoBack = true;
        sw.OnMode(GameMode.RolePanel, Logbook, T0);
        Assert.Equal(Exploration, sw.Tick(Logbook, T0.AddSeconds(2), false)?.To);
        // FSS then mapping: still back to the Logbook, not to Exploration.
        sw.OnMode(GameMode.Dss, Exploration, T0.AddSeconds(10));
        Assert.Equal(new PageRef("Body"), sw.Tick(Exploration, T0.AddSeconds(12), false)?.To);
        sw.OnMode(GameMode.Supercruise, new PageRef("Body"), T0.AddSeconds(20));
        var back = sw.Tick(new PageRef("Body"), T0.AddSeconds(22), false);
        Assert.Equal(Logbook, back?.To);
        Assert.True(back?.IsBack);
    }

    [Fact]
    public void Does_not_go_back_after_you_moved_on_yourself()
    {
        var (s, sw) = Make();
        s.GoBack = true;
        sw.OnMode(GameMode.RolePanel, Logbook, T0);
        sw.Tick(Logbook, T0.AddSeconds(2), false);
        var mine = new PageRef("Market", "cargo");
        sw.OnMode(GameMode.Supercruise, mine, T0.AddSeconds(10));
        Assert.Null(sw.Tick(mine, T0.AddSeconds(12), false));
    }

    [Fact]
    public void The_game_closing_opens_its_page_when_ticked()
    {
        var (s, sw) = Make();
        sw.OnMode(null, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(3), false)); // not ticked by default
        s.Rule(null).On = true;
        sw.OnMode(null, Logbook, T0);
        Assert.Equal(new PageRef("Dashboard", "session"), sw.Tick(Logbook, T0.AddSeconds(3), false)?.To);
    }

    [Fact]
    public void Off_does_nothing()
    {
        var (s, sw) = Make();
        s.SwitchPages = false;
        sw.OnMode(GameMode.RolePanel, Logbook, T0);
        Assert.Null(sw.Tick(Logbook, T0.AddSeconds(3), false));
    }
}
