using System.Text.Json;
using EdVektor.Journal;
using EdVektor.Services.Alerts;

namespace EdVektor.Services.Tests;

public class CustomAlertTests
{
    private const string Sys = "Pro Aec WO-P c19-39";
    private const long Address = 10807647;

    private static void Feed(SystemScanTracker t, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        t.Observe(root.GetProperty("event").GetString()!, root.GetProperty("timestamp").GetDateTimeOffset(), root);
    }

    private static SystemScanTracker System()
    {
        var t = new SystemScanTracker();
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:21:42Z", "event":"FSDJump", "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "StarPos":[0,0,1000] }""");
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:22:00Z", "event":"Scan", "ScanType":"AutoScan", "BodyName":"{{Sys}} A", "BodyID":1, "Parents":[{"Null":0}], "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":0, "StarType":"K", "Subclass":2, "StellarMass":0.8, "Radius":600000000.0, "SurfaceTemperature":4765.0, "Luminosity":"Va", "WasDiscovered":true, "WasMapped":false }""");
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:23:00Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"{{Sys}} A 3", "BodyID":4, "Parents":[{"Star":1}], "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":1234.5, "TidalLock":true, "TerraformState":"", "PlanetClass":"Earthlike body", "Atmosphere":"", "Volcanism":"", "MassEM":0.5, "Radius":3500000.0, "SurfaceGravity":5.88399, "SurfaceTemperature":250.0, "SurfacePressure":101325.0, "Landable":false, "SemiMajorAxis":2997924580.0, "OrbitalPeriod":864000.0, "RotationPeriod":-86400.0, "WasDiscovered":false, "WasMapped":false }""");
        return t;
    }

    private static readonly string Mapped = $$"""{ "timestamp":"2026-10-27T21:30:00Z", "event":"SAAScanComplete", "BodyName":"{{Sys}} A 3", "SystemAddress":{{Address}}, "BodyID":4, "ProbesUsed":6, "EfficiencyTarget":7 }""";

    private static AlertContext Context(SystemScanTracker t, string json, AlertFacts? facts = null)
    {
        Feed(t, json);
        var e = JsonDocument.Parse(json).RootElement.Clone();
        return new AlertContext(e.GetProperty("event").GetString()!, e.GetProperty("timestamp").GetDateTimeOffset(), e, t.Current, facts);
    }

    private static CustomAlertDef Def(string when, string text, params string[] vars) => new()
    {
        Name = "Mapped",
        When = when,
        Text = text,
        Vars = [.. vars.Select(v => v.Contains(':') ? new CustomVar { Key = v[..v.IndexOf(':')], Field = v[(v.IndexOf(':') + 1)..] } : new CustomVar { Key = v })],
    };

    [Fact]
    public void WeeRuzs_example_fills_in_system_body_and_value()
    {
        var c = Context(System(), Mapped);
        var def = Def("{SAAScanComplete}", "Mapped {1} {2}, value mapped {3}.", "system.name", "body.short", "body.mappedvalue");
        var a = CustomTemplate.Evaluate(def, c)!;
        Assert.Equal("Mapped", a.Title);
        Assert.Matches(@"^Mapped Pro Aec WO-P c19-39 A 3, value mapped [\d.]+M CR\.$", a.Text);
        Assert.Matches(@"^Mapped Pro Aec WO-P c19-39 A 3, value mapped [\d.]+ million\.$", a.Speech);
        Assert.Equal("custom:" + def.Id, a.Kind.Key);
    }

    [Fact]
    public void Other_events_and_conditions_that_do_not_hold_give_nothing()
    {
        var t = System();
        var def = Def("{FSSAllBodiesFound}", "All found");
        Assert.Null(CustomTemplate.Evaluate(def, Context(t, Mapped)));

        var probes = Def("SAAScanComplete, Scan", "{1} probes", "event.field:ProbesUsed");
        probes.Conditions = [new CustomCondition { Var = new CustomVar { Key = "event.field", Field = "ProbesUsed" }, Op = CompareOp.Above, Value = "6" }];
        Assert.Null(CustomTemplate.Evaluate(probes, Context(t, Mapped)));
        probes.Conditions[0].Op = CompareOp.Below;
        probes.Conditions[0].Value = "7";
        Assert.Equal("6 probes", CustomTemplate.Evaluate(probes, Context(t, Mapped))!.Text);

        var valuable = Def("SAAScanComplete", "{1}", "body.short");
        valuable.Conditions = [new CustomCondition { Var = new CustomVar { Key = "body.mappedvalue" }, Op = CompareOp.Above, Value = "1M" }];
        Assert.NotNull(CustomTemplate.Evaluate(valuable, Context(t, Mapped)));
        valuable.Conditions = [new CustomCondition { Var = new CustomVar { Key = "body.firstdiscovery" }, Op = CompareOp.IsYes }];
        Assert.NotNull(CustomTemplate.Evaluate(valuable, Context(t, Mapped)));
        valuable.Conditions[0].Op = CompareOp.IsNo;
        Assert.Null(CustomTemplate.Evaluate(valuable, Context(t, Mapped)));
    }

    [Fact]
    public void Event_fields_read_numbers_text_localised_and_nested()
    {
        var t = System();
        var json = $$"""{ "timestamp":"2026-10-27T21:31:00Z", "event":"FSSBodySignals", "BodyName":"{{Sys}} A 3", "BodyID":4, "SystemAddress":{{Address}}, "Signals":[ { "Type":"$SAA_SignalType_Biological;", "Type_Localised":"Biological", "Count":3 } ] }""";
        var c = Context(t, json);
        Assert.Equal("Biological", AlertVariables.Read(new CustomVar { Key = "event.field", Field = "Signals" }, c)!.Value.Text);
        Assert.Equal("3", AlertVariables.Read(new CustomVar { Key = "event.field", Field = "Signals.0.Count" }, c)!.Value.Text);
        Assert.Equal("Biological", AlertVariables.Read(new CustomVar { Key = "event.field", Field = "signals.0.type" }, c)!.Value.Text);
        Assert.Null(AlertVariables.Read(new CustomVar { Key = "event.field", Field = "Nope" }, c));

        var sold = Context(t, """{ "timestamp":"2026-10-27T22:00:00Z", "event":"MultiSellExplorationData", "TotalEarnings":12345678 }""");
        var v = AlertVariables.Read(new CustomVar { Key = "event.credits", Field = "TotalEarnings" }, sold)!.Value;
        Assert.Equal("12.3M CR", v.Text);
        Assert.Equal("12 million", v.Spoken);
    }

    [Fact]
    public void Body_system_commander_and_route_values()
    {
        var facts = new AlertFacts { Commander = "Jameson", Credits = 1_200_000_000, NextSystem = "Colonia", NextStar = "TTS", NextScoopable = false, JumpsLeft = 12 };
        var c = Context(System(), Mapped, facts);
        string T(string key) => AlertVariables.Read(new CustomVar { Key = key }, c)!.Value.Text;
        Assert.Equal("Earth-like world", T("body.type"));
        Assert.Equal("1,235 ls", T("body.distance"));
        Assert.Equal("yes", T("body.firstdiscovery"));
        Assert.Equal("6", T("body.probes"));
        Assert.Equal("yes", T("body.efficient"));
        Assert.Equal("K star", T("system.mainstar"));
        Assert.Equal("1,000 ly", T("system.fromsol"));
        Assert.Equal("Jameson", T("cmdr.name"));
        Assert.Equal("1.2B CR", T("cmdr.credits"));
        Assert.Equal("T Tauri star", T("route.nextstar"));
        Assert.Equal("no", T("route.scoopable"));
        Assert.Equal("12", T("route.jumps"));
        Assert.Equal("SAAScanComplete", T("event.name"));
    }

    [Fact]
    public void Missing_values_show_a_question_mark_and_are_said_as_unknown()
    {
        var c = new AlertContext("Music", DateTimeOffset.UtcNow, JsonDocument.Parse("""{ "event":"Music" }""").RootElement, null, null);
        var a = CustomTemplate.Make(Def("Music", "In {1} near {2}", "system.name", "body.name"), c);
        Assert.Equal("In ? near ?", a.Text);
        Assert.Equal("In unknown near unknown", a.Speech);
    }

    [Theory]
    [InlineData("{SAAScanComplete}", new[] { "SAAScanComplete" })]
    [InlineData("{Scan} {SAAScanComplete}", new[] { "Scan", "SAAScanComplete" })]
    [InlineData("Scan, FSDJump scan", new[] { "Scan", "FSDJump" })]
    public void Events_are_read_with_or_without_braces(string when, string[] events) =>
        Assert.Equal(events, CustomTemplate.Events(when));

    [Theory]
    [InlineData("1M", 1_000_000)]
    [InlineData("800k", 800_000)]
    [InlineData("2,500", 2500)]
    [InlineData("1.5B CR", 1_500_000_000)]
    public void Amounts_are_read(string text, double value) => Assert.Equal(value, CustomTemplate.ParseNumber(text));

    [Fact]
    public void Slots_count_the_highest_number_in_both_lines()
    {
        Assert.Equal(3, CustomTemplate.Slots("Mapped {1} {2}, value mapped {3}.", ""));
        Assert.Equal(4, CustomTemplate.Slots("{1}", "say {4}"));
        Assert.Equal(0, CustomTemplate.Slots("Nothing here", null));
    }

    [Fact]
    public void Saved_alerts_are_repaired()
    {
        var s = new AlertSettings { Custom = [new CustomAlertDef { Id = "", Vars = [null!, new CustomVar { Key = "", Field = " {ProbesUsed} " }] }, null!] }.Normalize();
        var d = Assert.Single(s.Custom);
        Assert.NotEmpty(d.Id);
        var v = Assert.Single(d.Vars);
        Assert.Equal(AlertVariables.EventName, v.Key);
        Assert.Equal("ProbesUsed", v.Field);
    }

    [Theory]
    [InlineData("Mapped {1} {2}, value mapped {3}", "Mapped {1} {2}, value mapped {3}.")]
    [InlineData("Mapped { 1 }!", "Mapped {1}!")]
    [InlineData("  Two\r\nlines\there  ", "Two lines here.")]
    [InlineData("<speak><audio src='x'/></speak>Hi", "speakaudio src='x'//speakHi.")]
    [InlineData("Say \"this\" \\ {now} {x} `rm`; ", "Say \"this\" now x rm.")]
    [InlineData("50% @ $5 * [ok] = #1 ✓", "50% @ $5 * [ok] = #1 ✓.")]
    [InlineData("Hi\u202Eevil\u200B there", "Hievil there.")]
    [InlineData("Done,", "Done.")]
    [InlineData("Åsa är på väg?", "Åsa är på väg?")]
    [InlineData("   ", "")]
    [InlineData("<<>>", "")]
    public void Lines_are_cleaned_and_end_with_a_full_stop(string line, string clean) =>
        Assert.Equal(clean, CustomTemplate.Sanitize(line));

    [Fact]
    public void Long_lines_are_cut_and_saved_alerts_cleaned()
    {
        var cut = CustomTemplate.Sanitize(string.Join(" ", Enumerable.Repeat("word", 100)));
        Assert.True(cut.Length <= CustomTemplate.MaxLine + 1);
        Assert.EndsWith("word.", cut);
        Assert.Equal(new string('x', CustomTemplate.MaxLine - 1) + ".", CustomTemplate.Sanitize(new string('x', CustomTemplate.MaxLine - 1) + "{12}"));

        var s = new AlertSettings { Custom = [new CustomAlertDef { Text = "Hello <b>{1}</b>", Speech = "say it" }], Draft = new CustomAlertDef { Text = "typing" } }.Normalize();
        Assert.Equal("Hello b{1}/b.", s.Custom[0].Text);
        Assert.Equal("say it.", s.Custom[0].Speech);
        Assert.Equal("typing", s.Draft!.Text);
    }

    [Fact]
    public void An_events_fields_are_listed_with_their_values()
    {
        var json = $$"""{ "timestamp":"2026-10-27T21:31:00Z", "event":"FSSBodySignals", "BodyName":"{{Sys}} A 3", "BodyID":4, "SystemAddress":{{Address}}, "Signals":[ { "Type":"$SAA_SignalType_Biological;", "Type_Localised":"Biological", "Count":3 }, { "Type":"$SAA_SignalType_Geological;", "Type_Localised":"Geological", "Count":2 } ] }""";
        var fields = Context(System(), json).Fields();
        Assert.Equal(["BodyName", "BodyID", "SystemAddress", "Signals.0.Type", "Signals.0.Count", "Signals.1.Type", "Signals.1.Count"], fields.Select(f => f.Path));
        Assert.Equal("Biological", fields.Single(f => f.Path == "Signals.0.Type").Example);
        Assert.Equal("2", fields.Single(f => f.Path == "Signals.1.Count").Example);
    }

    [Theory]
    [InlineData(null, "5.88")]
    [InlineData(0, "6")]
    [InlineData(3, "5.884")]
    [InlineData(CustomVar.AllDecimals, "5.88399")]
    public void Event_field_numbers_take_the_decimals_chosen(int? decimals, string text)
    {
        var json = """{ "timestamp":"2026-10-27T21:31:00Z", "event":"Touchdown", "Gravity":5.88399, "Distance":2997924580.12 }""";
        var c = Context(System(), json);
        Assert.Equal(text, AlertVariables.Read(new CustomVar { Key = AlertVariables.EventField, Field = "Gravity", Decimals = decimals }, c)!.Value.Text);
        if (decimals == CustomVar.AllDecimals)
            Assert.Equal("2,997,924,580.12", AlertVariables.Read(new CustomVar { Key = AlertVariables.EventField, Field = "Distance", Decimals = decimals }, c)!.Value.Text);
    }

    [Fact]
    public void Every_variable_has_a_unique_key() =>
        Assert.Equal(AlertVariables.All.Count, AlertVariables.All.Select(v => v.Key).Distinct().Count());
}
