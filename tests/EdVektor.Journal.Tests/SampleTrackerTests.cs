using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class SampleTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 25, 18, 0, 0, TimeSpan.Zero);
    private const double Radius = 1_500_000; // a small rocky moon, metres

    private static string Scan(string type, string species = "Stratum Tectonicas", string genus = "Stratum") =>
        $$"""{"event":"ScanOrganic","ScanType":"{{type}}","Genus_Localised":"{{genus}}","Species_Localised":"{{species}}","Variant_Localised":"{{species}} - Lime","SystemAddress":10,"Body":5}""";

    private static SurfacePosition At(double lat, double lon, double heading = 0) => new(lat, lon, heading, Radius, "Bleia AB-C d1 3 a");

    private static bool Feed(SampleTracker t, string line, SurfacePosition? here = null, int minute = 0)
    {
        using var doc = JsonDocument.Parse(line);
        return t.Observe(doc.RootElement.GetProperty("event").GetString()!, T0.AddMinutes(minute), doc.RootElement, here);
    }

    /// <summary>Degrees of latitude for <paramref name="metres"/> on the test moon.</summary>
    private static double Deg(double metres) => metres / Radius * 180 / Math.PI;

    [Fact]
    public void Follows_the_three_samples_and_where_each_was_taken()
    {
        var t = new SampleTracker();
        Feed(t, Scan("Log"), At(10, 20));
        var c = t.Current!;
        Assert.Equal("Stratum Tectonicas", c.Species);
        Assert.Equal("Lime", c.Colour);
        Assert.Equal(1, c.Stage);
        Assert.Equal(500, c.ColonyRangeM);
        Assert.Equal(19_010_800, c.BaseValue);

        Feed(t, Scan("Sample"), At(10 + Deg(600), 20), 1);
        Assert.Equal(2, c.Stage);
        Feed(t, Scan("Sample"), At(10 + Deg(1200), 20), 2);
        Feed(t, Scan("Analyse"), At(10 + Deg(1200), 20), 2);
        Assert.Same(c, t.Current);
        Assert.Equal(3, c.Stage);
        Assert.True(c.Complete);
        Assert.Equal(3, c.Points.Count);

        // A new plant replaces it.
        Feed(t, Scan("Log", "Bacterium Vesicula", "Bacterium"), At(11, 20), 3);
        Assert.Equal("Bacterium Vesicula", t.Current!.Species);
        Assert.Equal(1, t.Current.Stage);
    }

    [Fact]
    public void Leaving_the_planet_drops_the_plant()
    {
        var t = new SampleTracker();
        Feed(t, Scan("Log"), At(10, 20));
        Assert.True(Feed(t, """{"event":"SupercruiseEntry","StarSystem":"Bleia AB-C d1"}"""));
        Assert.Null(t.Current);
    }

    [Fact]
    public void Another_species_before_the_third_sample_starts_over()
    {
        var t = new SampleTracker();
        Feed(t, Scan("Log"), At(10, 20));
        Feed(t, Scan("Sample", "Bacterium Vesicula", "Bacterium"), At(10, 20));
        Assert.Equal("Bacterium Vesicula", t.Current!.Species);
        Assert.Equal(2, t.Current.Stage); // we missed its first sample
    }

    [Fact]
    public void Measures_the_distance_and_direction_to_earlier_samples()
    {
        var t = new SampleTracker();
        Feed(t, Scan("Log"), At(10, 20));
        var c = t.Current!;

        var north = At(10 + Deg(300), 20);
        Assert.InRange(c.NearestM(north, Radius)!.Value, 299, 301);

        // The sample is south of you: behind you facing north, to your right facing east.
        var (right, ahead) = Surface.Offset(north with { Heading = 0 }, c.Points[0], Radius, 0);
        Assert.InRange(ahead, -301, -299);
        Assert.InRange(right, -1, 1);
        (right, ahead) = Surface.Offset(north, c.Points[0], Radius, 90);
        Assert.InRange(right, 299, 301);
        Assert.InRange(ahead, -1, 1);
    }

    [Fact]
    public void Picks_up_the_saved_places_of_the_same_plant()
    {
        var replayed = new SampleTracker();
        Feed(replayed, Scan("Log"));
        Feed(replayed, Scan("Sample"), minute: 1);
        var saved = new SampleInProgress
        {
            Species = "Stratum Tectonicas", Genus = "Stratum", SystemAddress = 10, BodyId = 5, Started = T0, Stage = 2,
            Points = [new(10, 20), new(10.01, 20)],
        };
        replayed.Restore(saved);
        Assert.Equal(2, replayed.Current!.Points.Count);

        var other = new SampleTracker();
        Feed(other, Scan("Log"), minute: 5);
        other.Restore(saved);
        Assert.Empty(other.Current!.Points);
    }

    [Fact]
    public void Knows_the_colony_range_of_every_genus()
    {
        Assert.Equal(1000, SampleTracker.ColonyRange("Electricae Pluma", "Electricae"));
        Assert.Equal(800, SampleTracker.ColonyRange("Osseus Spiralis", "Osseus"));
        Assert.Equal(100, SampleTracker.ColonyRange("Roseum Brain Tree", "Brain Tree"));
        Assert.Equal(150, SampleTracker.ColonyRange("Unknown thing", "Aleoida"));
    }

    [Fact]
    public void Reads_the_surface_position_from_status_json()
    {
        using var doc = JsonDocument.Parse("""{"Flags":2097152,"Latitude":-12.5,"Longitude":140.25,"Heading":271,"Altitude":0,"BodyName":"Bleia AB-C d1 3 a","PlanetRadius":1500000.5}""");
        var s = StatusFile.ParseSurface(doc.RootElement)!;
        Assert.Equal(-12.5, s.Latitude);
        Assert.Equal(271, s.Heading);
        Assert.Equal(1500000.5, s.PlanetRadius);
        using var space = JsonDocument.Parse("""{"Flags":16777240}""");
        Assert.Null(StatusFile.ParseSurface(space.RootElement));
    }
}
