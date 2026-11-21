using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class BioPredictorTests
{
    private const string Sys = "Blau Eur MN-R d5-9";
    private const long Address = 320688278323;

    private static void Feed(SystemScanTracker t, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        t.Observe(root.GetProperty("event").GetString()!, root.GetProperty("timestamp").GetDateTimeOffset(), root);
    }

    // A body from EDEXO's test set (Blau Eur MN-R d5-9 B 3), as the journal writes it.
    private static SystemScanTracker System()
    {
        var t = new SystemScanTracker();
        Feed(t, $$"""{ "timestamp":"2026-11-01T10:00:00Z", "event":"FSDJump", "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "StarPos":[4593.59375,862.9375,4579.28125] }""");
        Feed(t, $$"""{ "timestamp":"2026-11-01T10:00:01Z", "event":"Scan", "BodyName":"{{Sys}} A", "BodyID":1, "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":0, "StarType":"F", "Subclass":0, "StellarMass":1.363281, "Radius":822722432, "AbsoluteMagnitude":3.35701, "SurfaceTemperature":7457, "Luminosity":"VI" }""");
        Feed(t, $$"""{ "timestamp":"2026-11-01T10:00:02Z", "event":"Scan", "BodyName":"{{Sys}} B", "BodyID":2, "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":7475.930078, "StarType":"M", "Subclass":5, "StellarMass":0.375, "Radius":346900992, "AbsoluteMagnitude":9.452271, "SurfaceTemperature":2823, "Luminosity":"Va" }""");
        Feed(t, $$"""{ "timestamp":"2026-11-01T10:00:03Z", "event":"Scan", "BodyName":"{{Sys}} B 3", "BodyID":15, "Parents":[{"Null":14},{"Star":2},{"Null":0}], "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":7697.577995, "TidalLock":false, "TerraformState":"", "PlanetClass":"High metal content body", "Atmosphere":"thin ammonia atmosphere", "AtmosphereType":"Ammonia", "AtmosphereComposition":[{"Name":"Ammonia","Percent":100}], "Volcanism":"", "MassEM":0.014207, "Radius":1578640.875, "SurfaceGravity":2.272141, "SurfaceTemperature":167.802887, "SurfacePressure":241.831421, "Landable":true, "Materials":[{"Name":"iron","Percent":21.800699},{"Name":"nickel","Percent":16.489134},{"Name":"sulphur","Percent":15.274707},{"Name":"carbon","Percent":12.844448},{"Name":"chromium","Percent":9.804499},{"Name":"phosphorus","Percent":8.223235},{"Name":"zinc","Percent":5.924614},{"Name":"vanadium","Percent":5.353493},{"Name":"cadmium","Percent":1.692923},{"Name":"molybdenum","Percent":1.423573},{"Name":"tellurium","Percent":1.168677}], "Composition":{"Ice":0,"Rock":0.658668,"Metal":0.341332}, "SemiMajorAxis":54513205.885887, "Eccentricity":0.173687, "OrbitalInclination":-4.076503, "Periapsis":323.865314, "OrbitalPeriod":5241380.3339, "AscendingNode":-169.977836, "MeanAnomaly":242.947223, "RotationPeriod":-14221454.69803, "AxialTilt":1.951075, "WasDiscovered":false, "WasMapped":false, "WasFootfalled":false }""");
        return t;
    }

    private static readonly string Signals = $$"""{ "timestamp":"2026-11-01T10:00:04Z", "event":"FSSBodySignals", "BodyName":"{{Sys}} B 3", "BodyID":15, "SystemAddress":{{Address}}, "Signals":[{"Type":"$SAA_SignalType_Biological;","Type_Localised":"Biological","Count":3}] }""";

    [Fact]
    public void Predicts_the_species_of_a_body_with_biological_signals()
    {
        var t = System();
        var body = t.Current!.Bodies[15];
        Assert.Null(body.Prediction);
        Assert.Equal(0, body.BioEstimate);

        Feed(t, Signals);
        var p = body.Prediction;
        Assert.NotNull(p);
        Assert.Contains(p.Likely, s => s.Genus == "Bacterium");
        Assert.True(p.Estimate > 0);
        // Nobody had set foot there: the estimate is five times the chance-weighted value.
        var plain = p.Likely.Sum(s => (s.Chance ?? 0) * s.Value);
        Assert.InRange(p.Estimate - plain * 5, -1, 1);
        Assert.Equal(p.Estimate, body.BioEstimate);
        Assert.Same(p, body.Prediction);
    }

    [Fact]
    public void A_sampled_genus_counts_through_the_sample_not_the_estimate()
    {
        var t = System();
        Feed(t, Signals);
        var body = t.Current!.Bodies[15];
        var before = body.BioEstimate;
        var bacterium = body.Prediction!.Likely.First(s => s.Genus == "Bacterium");

        Feed(t, $$"""{ "timestamp":"2026-11-01T10:10:00Z", "event":"ScanOrganic", "ScanType":"Log", "Genus":"$Codex_Ent_Bacterial_Genus_Name;", "Genus_Localised":"Bacterium", "Species_Localised":"{{bacterium.Species}}", "SystemAddress":{{Address}}, "Body":15 }""");
        var after = body.Prediction!;
        Assert.DoesNotContain(after.Likely, s => s.Genus == "Bacterium" && !s.Sampled);
        Assert.True(body.BioEstimate < before);
    }
}
