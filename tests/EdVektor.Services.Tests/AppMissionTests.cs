using System.Text.Json;
using System.Text.Json.Serialization;
using EdVektor.Services.AppMissions;

namespace EdVektor.Services.Tests;

public class AppMissionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 18, 0, 0, TimeSpan.Zero); // a Friday

    private static List<AppMission> Feed(MissionBoard b, DateTimeOffset ts, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        return b.Observe(e.GetProperty("event").GetString()!, ts, e, out _);
    }

    private static void At(MissionBoard b, DateTimeOffset ts, double x, double y = 0, double z = 0, long address = 1) =>
        Feed(b, ts, $$"""{ "event":"FSDJump", "StarSystem":"S{{address}}", "SystemAddress":{{address}}, "StarPos":[{{x}},{{y}},{{z}}], "JumpDist":40 }""");

    private static List<AppMission> Scan(MissionBoard b, DateTimeOffset ts, int id, string cls, bool discovered = true, long address = 1,
        string extra = "") =>
        Feed(b, ts, $$"""
            { "event":"Scan", "ScanType":"Detailed", "SystemAddress":{{address}}, "BodyID":{{id}}, "BodyName":"B {{id}}", "PlanetClass":"{{cls}}",
              "WasDiscovered":{{(discovered ? "true" : "false")}}, "WasMapped":false, "SurfaceGravity":9.81 {{extra}} }
            """);

    private static AppMission Offer(MissionBoard b, MissionTempo tempo, params MissionObjective[] objectives)
    {
        var m = new AppMission
        {
            Id = "T-" + b.State.Offers.Count, Template = "test" + b.State.Offers.Count, Category = MissionCategory.Exploration,
            Difficulty = MissionDifficulty.Medium, Tempo = tempo, Title = "Test", Objectives = [.. objectives], Points = 25, OfferedAt = T0,
            OfferEnds = tempo == MissionTempo.Daily ? MissionBoard.DayEnd(T0) : null,
            Window = tempo == MissionTempo.Timed ? TimeSpan.FromHours(1) : null,
        };
        b.State.Offers.Add(m);
        return m;
    }

    private static MissionObjective O(ObjectiveKind kind, double target, string? param = null, double threshold = 0) =>
        new() { Kind = kind, Target = target, Param = param, Threshold = threshold };

    [Fact]
    public void A_new_board_has_dailies_weeklies_and_contracts_and_a_timed_one_turns_up_later()
    {
        var b = new MissionBoard(rng: new Random(1));
        At(b, T0, 30000, 0, 5000);
        Assert.True(b.Tick(T0));
        Assert.Equal(MissionBoard.DailyOffers, b.State.Offers.Count(o => o.Tempo == MissionTempo.Daily));
        Assert.Equal(MissionBoard.WeeklyOffers, b.State.Offers.Count(o => o.Tempo == MissionTempo.Weekly));
        Assert.Equal(MissionBoard.ContractOffers, b.State.Offers.Count(o => o.Tempo == MissionTempo.Contract));
        Assert.DoesNotContain(b.State.Offers, o => o.Tempo == MissionTempo.Timed);
        Assert.Equal(b.State.Offers.Count, b.State.Offers.Select(o => o.Template).Distinct().Count());
        Assert.All(b.State.Offers, o => Assert.All(o.Objectives, x => Assert.False(string.IsNullOrWhiteSpace(x.Text))));
        Assert.All(b.State.Offers.Where(o => o.Tempo == MissionTempo.Daily), o => Assert.Equal(MissionBoard.DayEnd(T0), o.OfferEnds));

        var at = b.State.NextTimedAt!.Value;
        b.Tick(at);
        var timed = Assert.Single(b.State.Offers, o => o.Tempo == MissionTempo.Timed);
        Assert.Equal(at + MissionBoard.TimedLinger, timed.OfferEnds);
        Assert.NotNull(timed.Window);
        Assert.Same(timed, Assert.Single(b.TakeNewTimed()));
        Assert.Empty(b.TakeNewTimed());

        // It leaves the board when its time is up.
        b.Tick(at + MissionBoard.TimedLinger);
        Assert.DoesNotContain(b.State.Offers, o => o.Id == timed.Id);
    }

    [Fact]
    public void Deep_space_leaves_out_bubble_work_and_populated_space_has_it()
    {
        var deep = new MissionContext(31000, 25000, true, false, 60);
        var bubble = new MissionContext(120, 22000, true, true, 60);
        Assert.False(deep.Allows(MissionNeeds.Populated));
        Assert.False(deep.Allows(MissionNeeds.SellPoint));
        Assert.True(bubble.Allows(MissionNeeds.Populated));
        Assert.True((deep with { DockedLately = true }).CanSell);

        var rng = new Random(7);
        for (var i = 0; i < 300; i++)
        {
            var m = MissionGenerator.Make((MissionTempo)(i % 4), (MissionDifficulty)(i % 4 == 0 ? 3 : i % 3), deep, rng, T0, new HashSet<string>(), "X");
            Assert.NotNull(m);
            Assert.NotEqual(MissionCategory.Commerce, m!.Category);
            Assert.NotEqual(MissionCategory.DataSales, m.Category);
        }
        var categories = Enumerable.Range(0, 400)
            .Select(i => MissionGenerator.Make(MissionTempo.Contract, MissionDifficulty.Hard, bubble, rng, T0, new HashSet<string>(), "X")!.Category)
            .ToHashSet();
        Assert.Contains(MissionCategory.Commerce, categories);
        Assert.Contains(MissionCategory.DataSales, categories);
    }

    [Fact]
    public void Homeward_is_only_offered_far_from_home()
    {
        var near = new MissionContext(900, 20000, true, false, 60);
        var rng = new Random(3);
        for (var i = 0; i < 400; i++)
            Assert.NotEqual("homeward", MissionGenerator.Make(MissionTempo.Weekly, MissionDifficulty.Easy, near, rng, T0, new HashSet<string>(), "X")!.Template);
    }

    [Fact]
    public void Every_template_makes_a_mission_at_every_tempo_and_difficulty_it_allows()
    {
        var everywhere = new MissionContext(5000, 300, true, true, 55);
        var rng = new Random(11);
        foreach (var t in MissionTemplates.All)
            foreach (var tempo in t.Tempos)
                foreach (var d in Enum.GetValues<MissionDifficulty>().Where(d => d >= t.MinDifficulty))
                {
                    var objectives = t.Make(new Pick(d, tempo, rng, everywhere));
                    Assert.NotEmpty(objectives);
                    Assert.All(objectives, o =>
                    {
                        Assert.True(o.Target >= 1, $"{t.Key} {tempo} {d}: {o.Kind} target {o.Target}");
                        Assert.DoesNotContain("ObjectiveKind", MissionText.Line(o.Kind, o.Param, o.Threshold, o.Target));
                    });
                }
        Assert.Equal(MissionTemplates.All.Count, MissionTemplates.All.Select(t => t.Key).Distinct().Count());
    }

    [Fact]
    public void Points_grow_with_difficulty_tempo_and_objectives()
    {
        Assert.Equal(10, MissionGenerator.PointsFor(MissionDifficulty.Easy, MissionTempo.Daily, 1));
        Assert.Equal(300, MissionGenerator.PointsFor(MissionDifficulty.Elite, MissionTempo.Weekly, 1));
        Assert.Equal(75, MissionGenerator.PointsFor(MissionDifficulty.Hard, MissionTempo.Contract, 1));
        Assert.Equal(480, MissionGenerator.PointsFor(MissionDifficulty.Elite, MissionTempo.Weekly, 3));
    }

    [Fact]
    public void Scans_after_taking_it_count_once_each_and_complete_it()
    {
        var b = new MissionBoard();
        At(b, T0, 30000);
        var m = Offer(b, MissionTempo.Contract, O(ObjectiveKind.ScanClass, 2, "Water world"));
        Scan(b, T0.AddMinutes(1), 1, "Water world"); // before it was taken
        Assert.NotNull(b.Accept(m.Id, T0.AddMinutes(2)));
        Scan(b, T0.AddMinutes(3), 2, "Water world");
        Scan(b, T0.AddMinutes(4), 2, "Water world"); // the same body again
        Scan(b, T0.AddMinutes(5), 3, "Icy body");
        Assert.Equal(1, m.Objectives[0].Progress);
        var done = Scan(b, T0.AddMinutes(6), 4, "Water world");
        Assert.Same(m, Assert.Single(done));
        Assert.Equal(MissionState.Completed, m.State);
        Assert.Equal(25, b.State.Points);
        Assert.Equal(1, b.State.Completed);
        Assert.Empty(b.State.Active);
        Assert.Same(m, b.State.History[0]);
    }

    [Fact]
    public void Discover_needs_an_undiscovered_body()
    {
        var b = new MissionBoard();
        At(b, T0, 30000);
        var m = Offer(b, MissionTempo.Contract, O(ObjectiveKind.DiscoverClass, 2));
        b.Accept(m.Id, T0);
        Scan(b, T0.AddMinutes(1), 1, "Rocky body", discovered: true);
        Scan(b, T0.AddMinutes(2), 2, "Rocky body", discovered: false);
        Assert.Equal(1, m.Objectives[0].Progress);
    }

    [Fact]
    public void Mapping_with_the_efficiency_bonus_and_first_mapped()
    {
        var b = new MissionBoard();
        At(b, T0, 30000);
        var eff = Offer(b, MissionTempo.Contract, O(ObjectiveKind.MapEfficient, 1));
        var water = Offer(b, MissionTempo.Contract, O(ObjectiveKind.Map, 1, "Water world"), O(ObjectiveKind.MapFirst, 2));
        b.Accept(eff.Id, T0);
        b.Accept(water.Id, T0);
        Scan(b, T0.AddMinutes(1), 5, "Water world");
        Scan(b, T0.AddMinutes(1), 6, "Icy body");
        Feed(b, T0.AddMinutes(2), """{ "event":"SAAScanComplete", "SystemAddress":1, "BodyID":6, "ProbesUsed":9, "EfficiencyTarget":6 }""");
        Assert.Equal(0, eff.Objectives[0].Progress);
        Assert.Equal(1, water.Objectives[1].Progress);
        Assert.Equal(0, water.Objectives[0].Progress);
        var done = Feed(b, T0.AddMinutes(3), """{ "event":"SAAScanComplete", "SystemAddress":1, "BodyID":5, "ProbesUsed":4, "EfficiencyTarget":6 }""");
        Assert.Equal(2, done.Count);
    }

    [Fact]
    public void Exobiology_counts_analysed_species_and_genera()
    {
        var b = new MissionBoard();
        var genus = Offer(b, MissionTempo.Contract, O(ObjectiveKind.AnalyseGenus, 1, "Bacterium"));
        var genera = Offer(b, MissionTempo.Contract, O(ObjectiveKind.Genera, 2));
        b.Accept(genus.Id, T0);
        b.Accept(genera.Id, T0);
        Feed(b, T0.AddMinutes(1), """{ "event":"ScanOrganic", "ScanType":"Sample", "Genus_Localised":"Bacterium", "Species_Localised":"Bacterium Aurasus", "SystemAddress":1, "Body":3 }""");
        Assert.Equal(0, genus.Objectives[0].Progress);
        Feed(b, T0.AddMinutes(2), """{ "event":"ScanOrganic", "ScanType":"Analyse", "Genus_Localised":"Bacterium", "Species_Localised":"Bacterium Aurasus", "SystemAddress":1, "Body":3 }""");
        Assert.Equal(MissionState.Completed, genus.State);
        Feed(b, T0.AddMinutes(3), """{ "event":"ScanOrganic", "ScanType":"Analyse", "Genus_Localised":"Bacterium", "Species_Localised":"Bacterium Cerbrus", "SystemAddress":1, "Body":3 }""");
        Assert.Equal(1, genera.Objectives[0].Progress);
        Feed(b, T0.AddMinutes(4), """{ "event":"ScanOrganic", "ScanType":"Analyse", "Genus_Localised":"Stratum", "Species_Localised":"Stratum Tectonicas", "SystemAddress":1, "Body":3 }""");
        Assert.Equal(MissionState.Completed, genera.State);
    }

    [Fact]
    public void Travel_counts_jumps_distance_and_how_far_out_you_got()
    {
        var b = new MissionBoard();
        At(b, T0, 30000, address: 1);
        var dist = Offer(b, MissionTempo.Contract, O(ObjectiveKind.Distance, 100), O(ObjectiveKind.Jumps, 3));
        var outward = Offer(b, MissionTempo.Contract, O(ObjectiveKind.Outward, 70));
        b.Accept(dist.Id, T0);
        b.Accept(outward.Id, T0);
        Assert.Equal(30000, outward.Objectives[0].Base);
        At(b, T0.AddMinutes(1), 30040, address: 2);
        At(b, T0.AddMinutes(2), 30000, address: 3);
        Assert.Equal(40, outward.Objectives[0].Progress, 3);
        At(b, T0.AddMinutes(3), 30075, address: 4);
        Assert.Equal(MissionState.Completed, dist.State);
        Assert.Equal(MissionState.Completed, outward.State);
    }

    [Fact]
    public void A_landing_on_high_gravity_needs_the_body_scanned_in_the_system()
    {
        var b = new MissionBoard();
        At(b, T0, 30000);
        var m = Offer(b, MissionTempo.Contract, O(ObjectiveKind.Landing, 1, threshold: 2));
        b.Accept(m.Id, T0);
        Scan(b, T0.AddMinutes(1), 1, "Rocky body", extra: """, "Landable":true""");
        Feed(b, T0.AddMinutes(1), """{ "event":"Scan", "ScanType":"Detailed", "SystemAddress":1, "BodyID":2, "PlanetClass":"High metal content body", "SurfaceGravity":24.5, "Landable":true }""");
        Feed(b, T0.AddMinutes(2), """{ "event":"Touchdown", "PlayerControlled":true, "SystemAddress":1, "BodyID":1 }""");
        Assert.Equal(0, m.Objectives[0].Progress);
        Feed(b, T0.AddMinutes(3), """{ "event":"Touchdown", "PlayerControlled":true, "SystemAddress":1, "BodyID":2 }""");
        Assert.Equal(MissionState.Completed, m.State);
    }

    [Fact]
    public void A_postcard_needs_the_star_in_the_system()
    {
        var b = new MissionBoard();
        var m = Offer(b, MissionTempo.Contract, O(ObjectiveKind.Postcard, 1, "neutron"));
        b.Accept(m.Id, T0);
        Feed(b, T0.AddMinutes(1), """{ "event":"StartJump", "JumpType":"Hyperspace", "StarSystem":"N1", "StarClass":"N" }""");
        At(b, T0.AddMinutes(2), 30000, address: 9);
        Feed(b, T0.AddMinutes(3), """{ "event":"Screenshot", "System":"N1", "Body":"N1" }""");
        Assert.Equal(MissionState.Completed, m.State);
    }

    [Fact]
    public void Lines_after_the_deadline_do_not_count_and_the_mission_fails()
    {
        var b = new MissionBoard();
        var m = Offer(b, MissionTempo.Timed, O(ObjectiveKind.Jumps, 2));
        b.Accept(m.Id, T0);
        Assert.Equal(T0.AddHours(1), m.Deadline);
        At(b, T0.AddMinutes(10), 1, address: 2);
        At(b, T0.AddMinutes(70), 2, address: 3);
        Assert.Equal(1, m.Objectives[0].Progress);
        b.Tick(T0.AddMinutes(61));
        Assert.Equal(MissionState.Failed, m.State);
        Assert.Equal(1, b.State.Failed);
        Assert.Equal(0, b.State.Points);
    }

    [Fact]
    public void Declining_and_abandoning()
    {
        var b = new MissionBoard();
        var c = Offer(b, MissionTempo.Contract, O(ObjectiveKind.Jumps, 2));
        var d = Offer(b, MissionTempo.Daily, O(ObjectiveKind.Jumps, 2));
        Assert.True(b.Decline(c.Id, T0));
        Assert.Single(b.State.ContractRefills);
        Assert.NotNull(b.Accept(d.Id, T0));
        Assert.True(b.Abandon(d.Id, T0.AddMinutes(1)));
        Assert.Equal(MissionState.Abandoned, b.State.History[0].State);
        Assert.Empty(b.State.Active);
    }

    [Fact]
    public void No_more_than_eight_at_a_time()
    {
        var b = new MissionBoard();
        for (var i = 0; i < MissionBoard.MaxActive + 1; i++) Offer(b, MissionTempo.Contract, O(ObjectiveKind.Jumps, 2));
        foreach (var m in b.State.Offers.ToList().Take(MissionBoard.MaxActive)) Assert.NotNull(b.Accept(m.Id, T0));
        Assert.Null(b.Accept(b.State.Offers[0].Id, T0));
    }

    [Fact]
    public void A_daily_streak_adds_points()
    {
        var b = new MissionBoard();
        for (var day = 0; day < 3; day++)
        {
            var t = T0.AddDays(day);
            var m = Offer(b, MissionTempo.Daily, O(ObjectiveKind.Jumps, 1));
            m.OfferEnds = MissionBoard.DayEnd(t);
            b.Accept(m.Id, t);
            At(b, t.AddMinutes(1), day, address: 100 + day);
            Assert.Equal(MissionBoard.StreakBonus(day + 1), m.Bonus);
        }
        Assert.Equal(3, b.State.Streak);
        Assert.Equal(3 * 25 + 5 + 10, b.State.Points);
        Assert.Equal(3, b.StreakNow(T0.AddDays(3)));
        Assert.Equal(0, b.StreakNow(T0.AddDays(4)));
    }

    [Fact]
    public void Reading_the_journal_again_counts_afresh_but_never_loses_progress()
    {
        var b = new MissionBoard();
        var m = Offer(b, MissionTempo.Contract, O(ObjectiveKind.Jumps, 5), O(ObjectiveKind.Distance, 1000));
        b.Accept(m.Id, T0);
        At(b, T0.AddMinutes(1), 1, address: 2);
        At(b, T0.AddMinutes(2), 2, address: 3);
        m.Objectives[1].Progress = 500; // saved, but its lines are gone from the journal

        b.BeginReplay();
        At(b, T0.AddMinutes(-5), 0, address: 1); // before it was taken
        At(b, T0.AddMinutes(1), 1, address: 2);
        At(b, T0.AddMinutes(2), 2, address: 3);
        At(b, T0.AddMinutes(3), 3, address: 4); // played while the app was closed
        b.EndReplay();
        Assert.Equal(3, m.Objectives[0].Progress);
        Assert.Equal(500, m.Objectives[1].Progress);
    }

    [Fact]
    public void The_state_saves_and_reads_back()
    {
        var b = new MissionBoard(rng: new Random(5));
        At(b, T0, 30000);
        b.Tick(T0);
        b.Accept(b.State.Offers[0].Id, T0);
        var options = new JsonSerializerOptions { IncludeFields = true, Converters = { new JsonStringEnumConverter() } };
        var json = JsonSerializer.Serialize(b.State, options);
        var back = JsonSerializer.Deserialize<MissionBoardState>(json, options)!;
        Assert.Equal(b.State.Offers.Count, back.Offers.Count);
        Assert.Equal(b.State.Active[0].Id, back.Active[0].Id);
        Assert.Equal(b.State.Active[0].Objectives[0].Text, back.Active[0].Objectives[0].Text);
        Assert.Equal(b.State.DailyKey, back.DailyKey);
        // The same day does not make a new board.
        var daily = back.Offers.Where(o => o.Tempo == MissionTempo.Daily).Select(o => o.Id).ToList();
        new MissionBoard(back).Tick(T0.AddMinutes(1));
        Assert.Equal(daily, back.Offers.Where(o => o.Tempo == MissionTempo.Daily).Select(o => o.Id).ToList());
    }

    [Fact]
    public void The_week_starts_thursday_at_seven()
    {
        Assert.Equal(new DateTimeOffset(2026, 11, 26, 7, 0, 0, TimeSpan.Zero), MissionBoard.WeekStart(T0));
        Assert.Equal(new DateTimeOffset(2026, 11, 19, 7, 0, 0, TimeSpan.Zero),
            MissionBoard.WeekStart(new DateTimeOffset(2026, 11, 26, 6, 59, 0, TimeSpan.Zero)));
        Assert.Equal(new DateTimeOffset(2026, 11, 26, 7, 0, 0, TimeSpan.Zero),
            MissionBoard.WeekStart(new DateTimeOffset(2026, 11, 26, 7, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Lines_read_well()
    {
        Assert.Equal("Scan a water world", MissionText.Line(ObjectiveKind.ScanClass, "Water world", 0, 1));
        Assert.Equal("Scan 3 Earth-like worlds", MissionText.Line(ObjectiveKind.ScanClass, "Earthlike body", 0, 3));
        Assert.Equal("Map 4 bodies within the efficiency target", MissionText.Line(ObjectiveKind.MapEfficient, null, 0, 4));
        Assert.Equal("Sell 8M CR of cartographic data", MissionText.Line(ObjectiveKind.SellCartographic, null, 0, 8e6));
        Assert.Equal("Make 10 jumps of 55 ly or more", MissionText.Line(ObjectiveKind.LongJump, null, 55, 10));
        Assert.Equal("Take a screenshot with a black hole", MissionText.Line(ObjectiveKind.Postcard, "blackhole", 0, 1));
        Assert.Equal(1500, Pick.Tidy(1530));
        Assert.Equal(250, Pick.Tidy(240));
    }
}
