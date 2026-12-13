using System.Text.Json;
using EdVektor.Journal;
using EdVektor.Services.Alerts;

namespace EdVektor.Services.Tests;

public class AlertTests
{
    private const string Sys = "Pro Aec WO-P c19-39";
    private const long Address = 10807647;
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 20, 0, 0, TimeSpan.Zero);

    private static void Feed(SystemScanTracker t, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        t.Observe(root.GetProperty("event").GetString()!, root.GetProperty("timestamp").GetDateTimeOffset(), root);
    }

    private static string Jump() =>
        $$"""{ "timestamp":"2026-10-27T21:21:42Z", "event":"FSDJump", "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "StarPos":[1.5,-2,3] }""";

    private static string Star(int id, string name, string type) =>
        $$"""{ "timestamp":"2026-10-27T21:22:00Z", "event":"Scan", "ScanType":"AutoScan", "BodyName":"{{name}}", "BodyID":{{id}}, "Parents":[{"Null":0}], "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":0, "StarType":"{{type}}", "Subclass":2, "StellarMass":0.8, "Radius":600000000.0, "SurfaceTemperature":4765.0, "Luminosity":"Va", "WasDiscovered":true, "WasMapped":false }""";

    private static string Planet(int id, string name, string cls, bool discovered = false, string atmosphere = "") =>
        $$"""{ "timestamp":"2026-10-27T21:23:00Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"{{name}}", "BodyID":{{id}}, "Parents":[{"Star":1}], "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":16, "TidalLock":true, "TerraformState":"", "PlanetClass":"{{cls}}", "Atmosphere":"{{atmosphere}}", "Volcanism":"", "MassEM":0.5, "Radius":3500000.0, "SurfaceGravity":5.88399, "SurfaceTemperature":250.0, "SurfacePressure":101325.0, "Landable":true, "SemiMajorAxis":2997924580.0, "OrbitalPeriod":864000.0, "RotationPeriod":-86400.0, "WasDiscovered":{{(discovered ? "true" : "false")}}, "WasMapped":false, "WasFootfalled":false }""";

    private static string BioSignals(int id, string name, int count) =>
        $$"""{ "timestamp":"2026-10-27T21:23:01Z", "event":"FSSBodySignals", "BodyName":"{{name}}", "BodyID":{{id}}, "SystemAddress":{{Address}}, "Signals":[ { "Type":"$SAA_SignalType_Biological;", "Type_Localised":"Biological", "Count":{{count}} } ] }""";

    private static string Analyse(int id, string species) =>
        $$"""{ "timestamp":"2026-10-27T22:00:00Z", "event":"ScanOrganic", "ScanType":"Analyse", "Genus":"$Codex_Ent_Stratum_Genus_Name;", "Genus_Localised":"Stratum", "Species":"$Codex_Ent_Stratum_07_Name;", "Species_Localised":"{{species}}", "SystemAddress":{{Address}}, "Body":{{id}} }""";

    private static SystemScanTracker System()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Feed(t, Star(1, Sys + " A", "K"));
        return t;
    }

    [Fact]
    public void A_valuable_body_is_told_once_and_what_was_there_before_is_not()
    {
        var t = System();
        Feed(t, Planet(3, Sys + " A 1", "Earthlike body"));
        var watch = new ExplorationAlerts();
        watch.Seed(t.Current, 1_000_000);
        Assert.Empty(watch.Check(t.Current!, 1_000_000, _ => true, Now));

        Feed(t, Planet(4, Sys + " A 2", "Water world"));
        var alerts = watch.Check(t.Current!, 1_000_000, _ => true, Now);
        var a = Assert.Single(alerts);
        Assert.Equal(AlertKind.ValuableBody, a.Kind);
        Assert.Equal(AlertTone.Gold, a.Tone);
        Assert.Equal("Water world · A 2", a.Title);
        Assert.Contains("First discovery", a.Text);
        Assert.StartsWith("Water world, A 2. Worth about ", a.Speech);
        Assert.Contains("when mapped", a.Speech);
        Assert.EndsWith(" CR", a.Value);

        Assert.Empty(watch.Check(t.Current!, 1_000_000, _ => true, Now));
    }

    [Fact]
    public void Biological_signals_are_told_and_a_valuable_body_tells_them_too()
    {
        var t = System();
        var watch = new ExplorationAlerts();
        watch.Seed(t.Current, long.MaxValue);
        Feed(t, BioSignals(5, Sys + " A 3", 3));
        Feed(t, Planet(5, Sys + " A 3", "Rocky body", discovered: true, atmosphere: "thin carbon dioxide atmosphere"));
        var a = Assert.Single(watch.Check(t.Current!, long.MaxValue, _ => true, Now));
        Assert.Equal(AlertKind.BioSignals, a.Kind);
        Assert.Equal("3 bio signals · A 3", a.Title);
        Assert.StartsWith("3 biological signals on A 3.", a.Speech);

        // A body that is both: one alert, the bio one, gold, with what mapping adds.
        Feed(t, BioSignals(6, Sys + " A 4", 2));
        Feed(t, Planet(6, Sys + " A 4", "Earthlike body"));
        var both = Assert.Single(watch.Check(t.Current!, 1_000_000, _ => true, Now));
        Assert.Equal(AlertKind.BioSignals, both.Kind);
        Assert.Equal(AlertTone.Gold, both.Tone);
        Assert.StartsWith("2 biological signals on A 4.", both.Speech);
        Assert.Contains(" mapped and sampled.", both.Speech);
        Assert.DoesNotContain("when mapped", both.Speech);
    }

    [Fact]
    public void With_bio_alerts_off_a_valuable_bio_planet_still_gets_one_alert_as_valuable()
    {
        var t = System();
        var watch = new ExplorationAlerts();
        watch.Seed(t.Current, 1_000_000);
        Feed(t, BioSignals(6, Sys + " A 4", 2));
        Feed(t, Planet(6, Sys + " A 4", "Earthlike body"));
        var a = Assert.Single(watch.Check(t.Current!, 1_000_000, k => k != AlertKind.BioSignals, Now));
        Assert.Equal(AlertKind.ValuableBody, a.Kind);
        Assert.StartsWith("2 biological signals on A 4.", a.Speech);
        Assert.Empty(watch.Check(t.Current!, 1_000_000, _ => true, Now));
    }

    [Fact]
    public void A_species_analysed_tells_its_payout_with_first_footfall()
    {
        var t = System();
        Feed(t, BioSignals(5, Sys + " A 3", 1));
        Feed(t, Planet(5, Sys + " A 3", "Rocky body", discovered: true));
        var watch = new ExplorationAlerts();
        watch.Seed(t.Current, long.MaxValue);
        Feed(t, Analyse(5, "Stratum Tectonicas"));
        var a = Assert.Single(watch.Check(t.Current!, long.MaxValue, _ => true, Now));
        Assert.Equal(AlertKind.SpeciesAnalysed, a.Kind);
        Assert.Equal("Stratum Tectonicas analysed", a.Title);
        Assert.Contains("with first footfall", a.Speech);
        Assert.Contains("×5", a.Text);
    }

    [Fact]
    public void Kinds_that_are_off_give_nothing()
    {
        var t = System();
        var watch = new ExplorationAlerts();
        watch.Seed(t.Current, 1_000_000);
        Feed(t, Planet(3, Sys + " A 1", "Earthlike body"));
        Assert.Empty(watch.Check(t.Current!, 1_000_000, _ => false, Now));
    }

    [Fact]
    public void Every_body_found_is_told_once()
    {
        var t = System();
        var watch = new ExplorationAlerts();
        watch.Seed(t.Current, long.MaxValue);
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:30:00Z", "event":"FSSAllBodiesFound", "SystemName":"{{Sys}}", "SystemAddress":{{Address}}, "Count":1 }""");
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:22:00Z", "event":"FSSDiscoveryScan", "Progress":1, "BodyCount":1, "NonBodyCount":0, "SystemName":"{{Sys}}", "SystemAddress":{{Address}} }""");
        var a = Assert.Single(watch.Check(t.Current!, long.MaxValue, _ => true, Now));
        Assert.Equal(AlertKind.AllBodiesFound, a.Kind);
        Assert.Empty(watch.Check(t.Current!, long.MaxValue, _ => true, Now));
    }

    private static RouteStop Stop(string name, string star) => new(name, null, star, null);

    [Fact]
    public void The_route_warns_once_per_next_star_that_cannot_be_scooped()
    {
        var route = new RouteAlerts();
        route.Seed(Stop("Start", "TTS"));
        Assert.Empty(route.Check(Stop("Start", "TTS"), _ => true, Now));
        Assert.Empty(route.Check(Stop("Scoop me", "K"), _ => true, Now));

        var a = Assert.Single(route.Check(Stop("Dry", "TTS"), _ => true, Now));
        Assert.Equal(AlertKind.NotScoopable, a.Kind);
        Assert.Equal("Next star is not scoopable. T Tauri star.", a.Speech);
        Assert.Empty(route.Check(Stop("Dry", "TTS"), _ => true, Now));

        var n = Assert.Single(route.Check(Stop("Boost", "N"), _ => true, Now));
        Assert.Equal(AlertKind.SpecialStar, n.Kind);
        Assert.Equal("Neutron star next. Not scoopable.", n.Speech);

        var wd = Assert.Single(route.Check(Stop("Dwarf", "DA"), k => k != AlertKind.SpecialStar, Now));
        Assert.Equal(AlertKind.NotScoopable, wd.Kind);
        Assert.Equal("Next star is a white dwarf. Not scoopable.", wd.Speech);
    }

    [Fact]
    public void A_planned_refuel_stop_is_told_once_on_arrival()
    {
        var route = new RouteAlerts();
        var refuel = new RouteStop("Fuel", 1, "K", null, new StopHints(true, false, true, false, null));
        var plain = new RouteStop("Plain", 2, "M", null, new StopHints(false, false, true, false, null));
        route.Seed(plain, plain);
        Assert.Null(route.Arrived(plain, _ => true, Now)); // still there: nothing new
        Assert.Null(route.Arrived(refuel, _ => false, Now)); // switched off
        Assert.Null(route.Arrived(plain, _ => true, Now));
        var a = route.Arrived(refuel, _ => true, Now);
        Assert.Equal(AlertKind.RefuelHere, a!.Kind);
        Assert.Contains("Fuel", a.Text);
        Assert.Null(route.Arrived(refuel, _ => true, Now)); // same stop again: once
        Assert.Null(route.Arrived(null, _ => true, Now));
    }

    [Fact]
    public void A_refuel_stop_whose_main_star_cannot_be_scooped_says_so()
    {
        var route = new RouteAlerts();
        var dry = new RouteStop("Dry", 3, "T", null, new StopHints(true, false, false, false, null));
        route.Seed(null, null);
        var a = route.Arrived(dry, _ => true, Now)!;
        Assert.Contains("another star", a.Speech);
        // On the way there the plain "not scoopable" warning is left out: the planner wants a refuel there.
        Assert.DoesNotContain(route.Check(dry, _ => true, Now), x => x.Kind == AlertKind.NotScoopable);
    }

    [Theory]
    [InlineData(2_412_000, "2.4 million", "2.4M CR")]
    [InlineData(850_400, "850 thousand", "850k CR")]
    [InlineData(19_010_800, "19 million", "19M CR")]
    [InlineData(1_250_000_000, "1.3 billion", "1.3B CR")]
    [InlineData(500, "500 credits", "500 CR")]
    public void Credits_are_written_and_said_short(long value, string spoken, string written)
    {
        Assert.Equal(spoken, AlertWords.Spoken(value));
        Assert.Equal(written, AlertWords.Credits(value));
    }

    [Fact]
    public void Bodies_are_named_without_the_system()
    {
        Assert.Equal("A 3 a", AlertWords.BodyShort(Sys + " A 3 a", Sys));
        Assert.Equal("the main star", AlertWords.BodyShort(Sys, Sys));
        Assert.Equal("Class 2 gas giant", AlertWords.PlanetType("Sudarsky class II gas giant"));
    }

    [Fact]
    public void Settings_have_each_kinds_defaults_until_changed()
    {
        var s = new AlertSettings();
        Assert.True(s.Wants(AlertKind.ValuableBody));
        Assert.False(s.Wants(AlertKind.SpecialStar));
        s.For(AlertKind.ValuableBody).Toast = false;
        Assert.True(s.Wants(AlertKind.ValuableBody)); // the voice is still on
        s.For(AlertKind.ValuableBody).Voice = false;
        Assert.False(s.Wants(AlertKind.ValuableBody));
        s.Enabled = false;
        Assert.False(s.Wants(AlertKind.BioSignals));

        var bad = new AlertSettings { Seconds = 999, MaxShown = 0, Kinds = null! }.Normalize();
        Assert.Equal(AlertSettings.MaxSeconds, bad.Seconds);
        Assert.Equal(AlertSettings.MinShown, bad.MaxShown);
        Assert.NotNull(bad.Kinds);
    }
}
