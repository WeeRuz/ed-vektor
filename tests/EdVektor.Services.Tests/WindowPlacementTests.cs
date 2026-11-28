using EdVektor.Services.Ui;

namespace EdVektor.Services.Tests;

public class WindowPlacementTests
{
    private static readonly ScreenRect Left = new(0, 0, 1920, 1040);
    private static readonly ScreenRect Right = new(1920, 0, 2560, 1400);

    [Fact]
    public void Window_on_a_monitor_stays_where_it_was()
    {
        var w = new ScreenRect(100, 80, 1400, 880);
        Assert.Equal(w, WindowPlacementFit.Fit(w, [Left]));
    }

    [Fact]
    public void Window_on_the_second_monitor_stays_there()
    {
        var w = new ScreenRect(2100, 200, 1400, 880);
        Assert.Equal(w, WindowPlacementFit.Fit(w, [Left, Right]));
    }

    [Fact]
    public void Window_on_an_unplugged_monitor_is_not_restored()
    {
        Assert.Null(WindowPlacementFit.Fit(new ScreenRect(2100, 200, 1400, 880), [Left]));
    }

    [Fact]
    public void Title_bar_above_every_screen_is_not_restored()
    {
        Assert.Null(WindowPlacementFit.Fit(new ScreenRect(100, -900, 1400, 880), [Left]));
    }

    [Fact]
    public void Window_hanging_off_an_edge_is_pulled_inside()
    {
        var fit = WindowPlacementFit.Fit(new ScreenRect(1700, 300, 1400, 880), [Left]);
        Assert.Equal(new ScreenRect(520, 160, 1400, 880), fit);
    }

    [Fact]
    public void Window_bigger_than_the_monitor_is_shrunk()
    {
        var fit = WindowPlacementFit.Fit(new ScreenRect(0, 0, 2560, 1400), [Left]);
        Assert.Equal(Left, fit);
    }

    [Fact]
    public void No_size_or_no_screens_is_not_restored()
    {
        Assert.Null(WindowPlacementFit.Fit(new ScreenRect(0, 0, 0, 0), [Left]));
        Assert.Null(WindowPlacementFit.Fit(new ScreenRect(0, 0, 800, 600), []));
    }

    [Fact]
    public void Maximised_window_moved_to_another_monitor_takes_its_restore_place_along()
    {
        // WeeRuz 2026-11-24: maximised on the left monitor, moved to the right one, reopened on the left.
        var normal = new ScreenRect(-8, 190, 958, 578);
        var moved = WindowPlacementFit.MoveTo(normal, Left, Right);
        Assert.Equal(new ScreenRect(1920, 190, 958, 578), moved);
        Assert.NotNull(WindowPlacementFit.Fit(moved, [Left, Right]));
        Assert.Equal(Right, new[] { Left, Right }.MaxBy(a => a.OverlapArea(moved)));
    }

    [Fact]
    public void Restore_place_moved_to_a_smaller_monitor_fits_inside_it()
    {
        var moved = WindowPlacementFit.MoveTo(new ScreenRect(2000, 300, 2400, 1300), Right, Left);
        Assert.Equal(new ScreenRect(0, 0, 1920, 1040), moved);
    }
}
