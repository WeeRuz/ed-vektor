using System.Text.Json;

namespace EdHelper.Journal.Tests;

public class ActivityTextTests
{
    private static string? Describe(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return ActivityText.Describe(doc.RootElement.GetProperty("event").GetString()!, doc.RootElement);
    }

    [Fact]
    public void Describes_a_jump() =>
        Assert.Equal("Jumped 8.13 ly to Sol", Describe("""{ "event":"FSDJump", "StarSystem":"Sol", "JumpDist":8.125 }"""));

    [Fact]
    public void Uses_localised_names() =>
        Assert.Equal("Logged in as CMDR Jameson (Solo), Krait Mk II, 1,234,567 Cr",
            Describe("""{ "event":"LoadGame", "Commander":"Jameson", "Ship":"krait_mkii", "Ship_Localised":"Krait Mk II", "GameMode":"Solo", "Credits":1234567 }"""));

    [Fact]
    public void Leaves_out_missing_fields() =>
        Assert.Equal("Docked at Jameson Memorial", Describe("""{ "event":"Docked", "StationName":"Jameson Memorial" }"""));

    [Fact]
    public void Survives_fields_of_the_wrong_type() =>
        Assert.Equal("Jumped to Sol", Describe("""{ "event":"FSDJump", "StarSystem":"Sol", "JumpDist":"far" }"""));

    [Fact]
    public void Ignores_events_that_are_not_activity() =>
        Assert.Null(Describe("""{ "event":"Music", "MusicTrack":"Exploration" }"""));

    [Fact]
    public void Sums_exobiology_sales() =>
        Assert.Equal("Sold exobiology data: 3,000 Cr",
            Describe("""{ "event":"SellOrganicData", "BioData":[ { "Value":1000, "Bonus":500 }, { "Value":1500, "Bonus":0 } ] }"""));

    [Fact]
    public void Counts_in_singular_and_plural() =>
        Assert.Equal("Honk: 1 body, 26 non-body signals",
            Describe("""{ "event":"FSSDiscoveryScan", "BodyCount":1, "NonBodyCount":26 }"""));
}
