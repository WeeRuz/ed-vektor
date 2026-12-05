using EdVektor.Services.Alerts;

namespace EdVektor.Services.Tests;

public class GravityAlertsTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    [Fact]
    public void Warns_once_per_planet_from_2_g_and_strongly_from_3_g()
    {
        var g = new GravityAlerts();
        Assert.Null(g.Near("X 1 a", "1 a", 1.4, _ => true, Now));
        var careful = g.Near("X 1 b", "1 b", 2.4, _ => true, Now)!;
        Assert.Equal(AlertTone.Warn, careful.Tone);
        Assert.Equal("Careful. 1 b has 2.4 g.", careful.Speech);
        Assert.Null(g.Near("X 1 b", "1 b", 2.4, _ => true, Now));
        var extreme = g.Near("X 1 c", "1 c", 3.2, _ => true, Now)!;
        Assert.Equal(AlertTone.Bad, extreme.Tone);
        Assert.Contains("extremely careful", extreme.Speech);
    }

    [Fact]
    public void Waits_for_the_scan_and_warns_again_after_leaving()
    {
        var g = new GravityAlerts();
        Assert.Null(g.Near("X 1 b", "1 b", null, _ => true, Now));
        Assert.NotNull(g.Near("X 1 b", "1 b", 2.4, _ => true, Now));
        Assert.Null(g.Near(null, "", null, _ => true, Now));
        Assert.NotNull(g.Near("X 1 b", "1 b", 2.4, _ => true, Now));
    }

    [Fact]
    public void Says_nothing_when_switched_off() =>
        Assert.Null(new GravityAlerts().Near("X 1 b", "1 b", 3.5, _ => false, Now));
}
