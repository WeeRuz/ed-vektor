using EdVektor.Services.Alerts;
using EdVektor.Services.Ui;

namespace EdVektor.Services.Tests;

public class EdgeSnapTests
{
    private static readonly ScreenRect Screen = new(0, 0, 1920, 1080);

    [Theory]
    [InlineData(1500, 300, 1560, 300, ScreenEdge.Right)]
    [InlineData(40, 300, 0, 300, ScreenEdge.Left)]
    [InlineData(800, 20, 800, 0, ScreenEdge.Top)]
    [InlineData(800, 760, 800, 792, ScreenEdge.Bottom)]
    [InlineData(2000, -50, 1560, 0, ScreenEdge.Right)] // dragged past the corner: back on the screen
    public void A_strip_goes_flush_against_the_nearest_edge(int x, int y, int ex, int ey, ScreenEdge edge)
    {
        var place = EdgeSnap.Place(new ScreenRect(x, y, 360, 288), Screen);
        Assert.Equal((ex, ey, edge), place);
    }

    [Fact]
    public void Works_on_a_second_screen()
    {
        var second = new ScreenRect(1920, 0, 2560, 1440);
        Assert.Equal((1920, 500, ScreenEdge.Left), EdgeSnap.Place(new ScreenRect(1950, 500, 360, 288), second));
    }

    [Fact]
    public void The_old_from_the_left_switch_becomes_the_left_edge()
    {
        var s = new AlertSettings { FromLeft = true }.Normalize();
        Assert.Equal(ScreenEdge.Left, s.Edge);
        Assert.False(s.FromLeft);
        Assert.Equal(ScreenEdge.Right, new AlertSettings().Normalize().Edge);
    }
}
