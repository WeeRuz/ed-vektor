using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class NotableRulesTests
{
    private const string Sys = "Pru Euq IV-Y c6";
    private const long Address = 1733456;

    private static void Feed(SystemScanTracker t, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        t.Observe(root.GetProperty("event").GetString()!, root.GetProperty("timestamp").GetDateTimeOffset(), root);
    }

    private static string Star(int id, string type) =>
        $$"""{ "timestamp":"2026-10-27T21:22:00Z", "event":"Scan", "ScanType":"AutoScan", "BodyName":"{{Sys}} {{(char)('A' + id)}}", "BodyID":{{id}}, "Parents":[{"Null":0}], "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":0, "StarType":"{{type}}", "Subclass":0, "StellarMass":1.2, "Radius":600000000.0, "SurfaceTemperature":4765.0, "Luminosity":"Va", "WasDiscovered":true, "WasMapped":false }""";

    private static string Planet(int id, string cls, string terraform = "", bool discovered = true, double mass = 0.5) =>
        $$"""{ "timestamp":"2026-10-27T21:23:00Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"{{Sys}} {{id}}", "BodyID":{{id}}, "Parents":[{"Star":0}], "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":500, "TidalLock":false, "TerraformState":"{{terraform}}", "PlanetClass":"{{cls}}", "Atmosphere":"", "Volcanism":"", "MassEM":{{mass}}, "Radius":3500000.0, "SurfaceGravity":5.8, "SurfaceTemperature":250.0, "SurfacePressure":0, "Landable":false, "SemiMajorAxis":2997924580.0, "OrbitalPeriod":864000.0, "RotationPeriod":86400.0, "WasDiscovered":{{(discovered ? "true" : "false")}}, "WasMapped":false }""";

    private static SystemScan System(params string[] events)
    {
        var t = new SystemScanTracker();
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:21:42Z", "event":"FSDJump", "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "StarPos":[1,2,3] }""");
        foreach (var e in events) Feed(t, e);
        return t.Current!;
    }

    private static ScannedBody Body(SystemScan s, int id) => s.Bodies[id];

    [Fact]
    public void Valuable_world_classes_and_terraformables_are_notable()
    {
        var s = System(Planet(1, "Earthlike body"), Planet(2, "Water world", "Terraformable"), Planet(3, "Ammonia world"),
            Planet(4, "Gas giant with water based life", mass: 300), Planet(5, "High metal content body", "Terraformable"),
            Planet(6, "Icy body"));
        var rules = new NotableRules();
        const long never = long.MaxValue;
        Assert.Equal([NotableReason.EarthLike], rules.Reasons(Body(s, 1), never));
        Assert.Equal([NotableReason.WaterWorld, NotableReason.Terraformable], rules.Reasons(Body(s, 2), never));
        Assert.Equal([NotableReason.AmmoniaWorld], rules.Reasons(Body(s, 3), never));
        Assert.Equal([NotableReason.GasGiantLife], rules.Reasons(Body(s, 4), never));
        Assert.Equal([NotableReason.Terraformable], rules.Reasons(Body(s, 5), never));
        Assert.Empty(rules.Reasons(Body(s, 6), never));
    }

    [Fact]
    public void High_value_uses_the_limit_given()
    {
        var s = System(Planet(1, "Icy body"));
        var b = Body(s, 1);
        Assert.Contains(NotableReason.HighValue, new NotableRules().Reasons(b, b.TotalValue));
        Assert.Empty(new NotableRules().Reasons(b, b.TotalValue + 1));
        Assert.Empty(new NotableRules { HighValue = false }.Reasons(b, 1));
    }

    [Fact]
    public void Stars_black_holes_and_neutron_stars_but_white_dwarfs_and_wolf_rayet_only_when_asked()
    {
        var s = System(Star(0, "H"), Star(1, "N"), Star(2, "DA"), Star(3, "WC"), Star(4, "K"));
        var rules = new NotableRules();
        Assert.Equal([NotableReason.BlackHole], rules.Reasons(Body(s, 0), 1));
        Assert.Equal([NotableReason.NeutronStar], rules.Reasons(Body(s, 1), 1));
        Assert.Empty(rules.Reasons(Body(s, 2), 1));
        Assert.Empty(rules.Reasons(Body(s, 3), 1));
        Assert.Empty(rules.Reasons(Body(s, 4), 1));
        var all = new NotableRules { WhiteDwarf = true, WolfRayet = true };
        Assert.Equal([NotableReason.WhiteDwarf], all.Reasons(Body(s, 2), 1));
        Assert.Equal([NotableReason.WolfRayet], all.Reasons(Body(s, 3), 1));
    }

    [Fact]
    public void Biological_signals_count_before_the_scan()
    {
        var s = System($$"""{ "timestamp":"2026-10-27T21:25:00Z", "event":"FSSBodySignals", "BodyName":"{{Sys}} 7", "BodyID":7, "SystemAddress":{{Address}}, "Signals":[ { "Type":"$SAA_SignalType_Biological;", "Type_Localised":"Biological", "Count":3 } ] }""");
        Assert.Equal([NotableReason.BioSignals], new NotableRules().Reasons(Body(s, 7), 1));
        Assert.Empty(new NotableRules { BioSignals = false }.Reasons(Body(s, 7), 1));
    }

    [Fact]
    public void Switched_off_rules_do_not_count()
    {
        var s = System(Planet(2, "Water world", "Terraformable"));
        Assert.Empty(new NotableRules { WaterWorld = false, Terraformable = false }.Reasons(Body(s, 2), long.MaxValue));
    }
}
