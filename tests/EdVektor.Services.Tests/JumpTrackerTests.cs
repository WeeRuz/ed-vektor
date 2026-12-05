using EdVektor.Journal;
using EdVektor.Services.Contextuals;

namespace EdVektor.Services.Tests;

public class JumpTrackerTests
{
    private static readonly DateTime T0 = new(2026, 12, 5, 19, 0, 0, DateTimeKind.Utc);
    // Supercruise (bit 4) + FsdCharging (bit 17); Flags2 FsdHyperdriveCharging (bit 19).
    private static readonly StatusFlags HyperCharging = new((1u << 4) | (1u << 17), 1u << 19, 0);
    private static readonly StatusFlags SupercruiseCharging = new(1u << 17, 0, 0);
    private static readonly StatusFlags Idle = new(1u << 4, 0, 0);

    [Fact]
    public void A_whole_jump_charges_jumps_and_arrives()
    {
        var j = new JumpTracker();
        j.Status(HyperCharging, T0);
        Assert.Equal(JumpPhase.Charging, j.Phase);
        Assert.InRange(j.Progress(T0.AddSeconds(2.5)), 0.1, JumpTracker.ChargeShare);
        j.StartJump("Hyperspace", "Col 285 Sector AB-C d1", "K", T0.AddSeconds(5));
        j.Status(Idle, T0.AddSeconds(5)); // the charge flag is gone once jumping: not a cancel
        Assert.Equal(JumpPhase.Jumping, j.Phase);
        Assert.Equal("Col 285 Sector AB-C d1", j.System);
        Assert.Equal(JumpTracker.ChargeShare, j.Progress(T0.AddSeconds(5)), 3);
        Assert.InRange(j.Progress(T0.AddSeconds(15)), 0.5, 0.7);
        // Slow jump: never full before arriving.
        Assert.InRange(j.Progress(T0.AddSeconds(60)), 0.9, 0.99);
        j.Arrived(T0.AddSeconds(25));
        Assert.Equal(1, j.Progress(T0.AddSeconds(25)));
        Assert.True(j.Update(T0.AddSeconds(25.3)));
        Assert.False(j.Update(T0.AddSeconds(26)));
    }

    [Fact]
    public void Supercruise_is_not_a_jump()
    {
        var j = new JumpTracker();
        j.Status(SupercruiseCharging, T0);
        Assert.Equal(JumpPhase.None, j.Phase);
        j.StartJump("Supercruise", null, null, T0.AddSeconds(4));
        Assert.Equal(JumpPhase.None, j.Phase);
    }

    [Fact]
    public void A_cancelled_charge_hides()
    {
        var j = new JumpTracker();
        j.Status(HyperCharging, T0);
        j.Status(Idle, T0.AddSeconds(2));
        Assert.Equal(JumpPhase.None, j.Phase);
    }

    [Fact]
    public void A_jump_without_an_end_gives_up()
    {
        var j = new JumpTracker();
        j.StartJump("Hyperspace", "Sol", "G", T0);
        Assert.Equal(0, j.Progress(T0));
        Assert.True(j.Update(T0.AddSeconds(30)));
        Assert.False(j.Update(T0 + JumpTracker.GiveUpAfter + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Learns_how_long_jumps_take()
    {
        var j = new JumpTracker();
        j.Learn([14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 500]);
        Assert.InRange(j.JumpSeconds, 14, 14.5);
        j.StartJump("Hyperspace", "Sol", "G", T0);
        j.Arrived(T0.AddSeconds(16));
        Assert.InRange(j.JumpSeconds, 14.4, 15.2);
    }
}
