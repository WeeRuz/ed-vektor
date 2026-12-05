using System.Text.Json;
using EdVektor.Journal;

namespace EdVektor.Journal.Tests;

public class ApproachTests
{
    private const uint Ship = StatusBits.HasLatLong | StatusBits.InMainShip;
    private const double R = 1_000_000;

    /// <summary>A point <paramref name="metresNorth"/> north of 0,0 at <paramref name="alt"/>.</summary>
    private static SurfacePosition At(double metresNorth, double alt, uint flags = Ship) =>
        new(metresNorth / R * 180 / Math.PI, 0, 0, R, "X 1 a", alt, flags);

    [Fact]
    public void Status_json_gives_altitude_and_flags()
    {
        using var doc = JsonDocument.Parse("""{"Flags":555745288,"Flags2":4096,"Latitude":1.5,"Longitude":-2,"Heading":90,"Altitude":2400,"BodyName":"X 1 a","PlanetRadius":1000000}""");
        var s = StatusFile.ParseSurface(doc.RootElement)!;
        Assert.Equal(2400, s.Altitude);
        Assert.Equal(555745288u, s.Flags);
        Assert.Equal(ApproachPhase.Glide, ApproachRules.Phase(s.Flags | StatusBits.InMainShip, s.Flags2));
    }

    [Theory]
    [InlineData(Ship | StatusBits.Supercruise, 0u, ApproachPhase.OrbitalCruise)]
    [InlineData(Ship, StatusBits.GlideMode, ApproachPhase.Glide)]
    [InlineData(Ship, 0u, ApproachPhase.Flight)]
    [InlineData(Ship | StatusBits.Landed, 0u, ApproachPhase.Landed)]
    [InlineData(StatusBits.HasLatLong | StatusBits.InSrv, 0u, ApproachPhase.None)]
    [InlineData(StatusBits.InMainShip, 0u, ApproachPhase.None)]
    public void Phase_from_flags(uint flags, uint flags2, ApproachPhase phase) =>
        Assert.Equal(phase, ApproachRules.Phase(flags, flags2));

    [Fact]
    public void Tracker_measures_sink_ground_speed_and_angle()
    {
        var t = new ApproachTracker();
        Assert.Null(t.Add(0, At(0, 3000)));
        Assert.Null(t.Add(1, At(100, 2900)));
        var m = t.Add(2, At(200, 2800))!;
        Assert.Equal(-100, m.VerticalSpeed, 1);
        Assert.Equal(100, m.GroundSpeed, 1);
        Assert.Equal(45, m.DescentAngle, 1);
        Assert.Equal(100, m.SinkRate, 1);
    }

    [Fact]
    public void Tracker_rides_over_bumpy_ground()
    {
        // Sinking 50 m/s at 100 m/s over hills ±40 m, read four times a second: the altitude above the ground jumps, the fit does not.
        var t = new ApproachTracker();
        ApproachMotion? m = null;
        for (var i = 0; i <= 40; i++)
            m = t.Add(i / 4.0, At(25 * i, 3000 - 12.5 * i + (i % 2 == 0 ? 40 : -40)));
        Assert.InRange(m!.VerticalSpeed, -56, -44);
        Assert.InRange(m.GroundSpeed, 95, 105);
    }

    [Fact]
    public void Tracker_does_not_take_an_unchanged_file_as_a_new_moment()
    {
        var t = new ApproachTracker();
        t.Add(0, At(0, 3000));
        t.Add(1, At(100, 2900));
        t.Add(1.9, At(100, 2900));
        var m = t.Add(2, At(200, 2800))!;
        Assert.Equal(-100, m.VerticalSpeed, 1);
    }

    [Fact]
    public void Tracker_turns_quickly_when_the_dive_changes()
    {
        // Level at 100 m/s for 4 s, then a 30° dive: within a second the shown angle is nearly there.
        var t = new ApproachTracker();
        double alt = 3000, x = 0;
        ApproachMotion? m = null;
        for (var i = 0; i <= 16; i++)
            m = t.Add(i / 4.0, At(x += 25, alt));
        for (var i = 17; i <= 20; i++)
            m = t.Add(i / 4.0, At(x += 25, alt -= 25 * Math.Tan(Math.PI / 6)));
        Assert.True(m!.DescentAngle > 27, $"angle {m.DescentAngle}");
    }

    [Fact]
    public void Follow_takes_big_steps_whole_and_small_ones_softly()
    {
        Assert.Equal(-60, ApproachTracker.Follow(-20, -60, 20));
        Assert.Equal(-20 + 0.3 * -1 + 0.7 * -1 / 20.0, ApproachTracker.Follow(-20, -21, 20), 6);
    }

    [Fact]
    public void Tracker_starts_over_when_the_altitude_reference_changes()
    {
        var t = new ApproachTracker();
        t.Add(0, At(0, 30000, Ship | StatusBits.AltitudeFromAverageRadius));
        t.Add(1, At(100, 29000, Ship | StatusBits.AltitudeFromAverageRadius));
        var before = t.Add(2, At(200, 28000, Ship | StatusBits.AltitudeFromAverageRadius));
        // The 26 km "drop" is the reference changing, not a dive: the motion stays as it was.
        Assert.Equal(before, t.Add(3, At(300, 2000)));
    }

    [Fact]
    public void Safe_sink_falls_with_altitude_and_gravity_and_rises_with_lift()
    {
        Assert.True(ApproachRules.SafeSink(2000, 1, 2) > ApproachRules.SafeSink(200, 1, 2));
        Assert.True(ApproachRules.SafeSink(2000, 0.3, 2) > ApproachRules.SafeSink(2000, 1.5, 2));
        Assert.True(ApproachRules.SafeSink(2000, 1, 3) > ApproachRules.SafeSink(2000, 1, 2));
        // (2 - 1) g × 9.81 × 0.5 = 4.9 m/s²; √(2 × 4.9 × 500) ≈ 70 m/s
        Assert.Equal(70, ApproachRules.SafeSink(500, 1, 2), 0);
        // More gravity than lift: only the crawl is safe.
        Assert.Equal(Math.Sqrt(2 * ApproachRules.MinBrake * 100), ApproachRules.SafeSink(100, 3, 2), 3);
        Assert.Equal(ApproachRules.MaxSafeSink, ApproachRules.SafeSink(1e7, 0.1, 4));
    }

    [Fact]
    public void Safe_path_reaches_the_ground_and_flattens()
    {
        var path = ApproachRules.SafePath(2000, 100, 1, 2);
        Assert.Equal((0.0, 2000.0), path[0]);
        Assert.True(path[^1].H < 1);
        double Slope(int i) => (path[i].H - path[i + 1].H) / (path[i + 1].X - path[i].X);
        Assert.True(Slope(0) > Slope(path.Count - 2));
    }

    [Fact]
    public void Learner_needs_two_braking_measurements_and_keeps_the_smaller()
    {
        var l = new LiftLearner();
        Assert.Null(l.Observe(0, new ApproachMotion(-100, 100)));
        // Braked 30 m/s in 3 s: 10 m/s².
        Assert.Null(l.Observe(3, new ApproachMotion(-70, 50)));
        // Then 15 m/s in 3 s: 5 m/s²; the smaller counts, with the angle the first braking began at (45°).
        var b = l.Observe(6, new ApproachMotion(-55, 50))!.Value;
        Assert.Equal(5, b.Decel, 3);
        Assert.Equal(45, b.Angle, 1);
    }

    [Fact]
    public void Learner_ignores_climbing_and_speeding_up()
    {
        var l = new LiftLearner();
        l.Observe(0, new ApproachMotion(-50, 50));
        Assert.Null(l.Observe(3, new ApproachMotion(-80, 50)));
        Assert.Null(l.Observe(6, new ApproachMotion(10, 50)));
    }

    [Fact]
    public void Book_starts_cautious_and_keeps_the_hardest_braking_per_sort_of_planet()
    {
        var book = new ShipBrakeBook();
        Assert.Equal(ShipBrakeModel.Default, book.For(7));
        Assert.Equal(ShipBrakeModel.Default, book.For(null));
        Assert.True(book.Add(7, new BrakeSeen(0.5, 0, 15)));
        Assert.False(book.Add(7, new BrakeSeen(0.52, 0, 10)));
        Assert.True(book.Add(7, new BrakeSeen(0.52, 0, 20)));
        Assert.False(book.Add(7, new BrakeSeen(0.5, 2, 30))); // thick air teaches nothing
        Assert.Single(book.Ships[7]);
        Assert.True(book.For(7).IsLearned);
    }

    [Fact]
    public void Book_works_out_thrust_from_brakings_on_airless_planets()
    {
        // A ship with 2.5 g of thrust brakes (2.5 - g) g.
        var rows = new[] { new BrakeSeen(0.5, 0, 2 * ApproachRules.G0), new BrakeSeen(2, 0, 0.5 * ApproachRules.G0) };
        var m = ShipBrakeBook.Fit(rows);
        Assert.Equal(2.5, m.LiftG, 3);
        Assert.Equal(0, m.AirG);
        Assert.Equal(0.5 * ApproachRules.G0, m.Capacity(2, 0), 3);
    }

    [Fact]
    public void Book_tells_air_from_thrust_with_brakings_at_different_pressures()
    {
        // 2.5 g of thrust, and each atm of air adds 1 g of braking.
        double D(double g, double atm) => (2.5 - g + atm) * ApproachRules.G0;
        var rows = new[]
        {
            new BrakeSeen(0.5, 0, D(0.5, 0)), new BrakeSeen(0.5, 0.1, D(0.5, 0.1)), new BrakeSeen(0.4, 0.2, D(0.4, 0.2)),
            new BrakeSeen(2, 0, D(2, 0)),
        };
        var m = ShipBrakeBook.Fit(rows);
        Assert.Equal(2.5, m.LiftG, 2);
        Assert.Equal(1, m.AirG, 2);
        // Only half the air's help is counted on.
        Assert.Equal((2.5 - 1 + 0.5 * 0.3) * ApproachRules.G0, m.Capacity(1, 0.3), 2);
    }

    [Fact]
    public void Book_counts_thin_air_brakings_short_when_air_cannot_be_told_apart()
    {
        var m = ShipBrakeBook.Fit([new BrakeSeen(0.5, 0.1, 2 * ApproachRules.G0)]);
        Assert.Equal(0.5 + 0.75 * 2, m.LiftG, 3);
        Assert.Equal(0, m.AirG);
    }

    [Fact]
    public void Book_leans_on_brakings_at_the_angle_you_fly()
    {
        var rows = new[] { new BrakeSeen(1, 0, 1 * ApproachRules.G0, 10), new BrakeSeen(1, 0, 3 * ApproachRules.G0, 70) };
        Assert.True(ShipBrakeBook.Fit(rows, 70).LiftG > 3.8);
        Assert.True(ShipBrakeBook.Fit(rows, 10).LiftG < 2.2);
    }
}
