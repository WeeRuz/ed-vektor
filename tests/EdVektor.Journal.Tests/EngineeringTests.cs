using System.Text.Json;
using EdVektor.Journal.Engineering;

namespace EdVektor.Journal.Tests;

public class EngineeringTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static void Feed(EngineeringTracker t, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        t.Observe(e.GetProperty("event").GetString()!, T0, e);
    }

    [Fact]
    public void Materials_are_read_with_grades_and_families()
    {
        var iron = Materials.Find("Iron")!;
        Assert.Equal(MaterialKind.Raw, iron.Kind);
        Assert.Equal(1, iron.Grade);
        Assert.Equal(300, iron.Cap);
        Assert.Equal("Category 4", iron.Category);
        Assert.Equal("Atypical Disrupted Wake Echoes", Materials.Find("$disruptedwakeechoes_name;")!.Name);
        Assert.False(Materials.Find("guardian_powercell")!.Tradeable);
        Assert.Equal("Guardian", Materials.Find("guardian_powercell")!.Category);
        Assert.NotNull(Materials.Find("tg_causticshard"));
        Assert.Null(Materials.Find("gold"));
        Assert.True(Materials.All.Count > 140);
    }

    [Fact]
    public void Blueprints_experimentals_and_engineers_load()
    {
        var data = EngineeringData.Instance;
        Assert.Contains("Frame Shift Drive", data.ModuleTypes);
        var fsd = data.BlueprintFor("int_hyperdrive_overcharge_size5_class5", "FSD_LongRange")!;
        Assert.Equal("Increased FSD Range", fsd.Name);
        Assert.Equal(5, fsd.MaxGrade);
        Assert.Equal("disruptedwakeechoes", fsd.Recipe(1)[0].Symbol);
        Assert.Contains(fsd.Engineers, e => e.Engineer == "Felicity Farseer" && e.MaxGrade == 5);
        Assert.Contains(data.ExperimentalsFor("Frame Shift Drive"), x => x.Name == "Mass Manager");
        Assert.Equal("Mass Manager", data.FindExperimental("special_fsd_heavy")!.Name);
        Assert.Equal("Deciat", data.FindEngineer("Felicity Farseer")!.System);
        Assert.Equal("Tod 'The Blaster' McQuinn", data.FindEngineer("Tod McQuinn")!.Name);
        Assert.Equal("Felicity Farseer", data.FindEngineer(300100)!.Name);
        // Seeker racks use the missile rack blueprints.
        Assert.NotEmpty(data.BlueprintsFor("hpt_basicmissilerack_fixed_small"));
    }

    [Fact]
    public void Module_types_and_ratings_come_from_journal_items()
    {
        Assert.Equal("Frame Shift Drive", ModuleType.Of("int_hyperdrive_overcharge_size5_class5"));
        Assert.Equal("Burst Laser", ModuleType.Of("Hpt_PulseLaserBurst_Fixed_Small"));
        Assert.Equal("Pulse Laser", ModuleType.Of("hpt_pulselaser_gimbal_medium"));
        Assert.Equal("Armour", ModuleType.Of("krait_mkii_armour_grade3"));
        Assert.Null(ModuleType.Of("int_cargorack_size4_class1"));
        Assert.Equal("5A", ModuleType.Rating("int_hyperdrive_overcharge_size5_class5"));
        Assert.Equal("3D", ModuleType.Rating("int_sensors_size3_class2"));
        Assert.Null(ModuleType.Rating("hpt_pulselaser_gimbal_medium"));
    }

    [Fact]
    public void Trader_ratios_follow_the_game()
    {
        Assert.Equal((6, 1), MaterialTrader.Ratio("iron", "zinc"));
        Assert.Equal((1, 3), MaterialTrader.Ratio("zinc", "iron"));
        Assert.Equal((216, 1), MaterialTrader.Ratio("iron", "selenium"));
        Assert.Equal((1296, 1), MaterialTrader.Ratio("disruptedwakeechoes", "dataminedwake"));
        // Across families: six times dearer.
        Assert.Equal((6, 1), MaterialTrader.Ratio("carbon", "iron"));
        Assert.Equal((2, 1), MaterialTrader.Ratio("vanadium", "iron"));
        Assert.Equal((36, 1), MaterialTrader.Ratio("iron", "vanadium"));
        // Never: raw for manufactured, the same thing, Guardian materials, commodities.
        Assert.Null(MaterialTrader.Ratio("iron", "gridresistors"));
        Assert.Null(MaterialTrader.Ratio("iron", "iron"));
        Assert.Null(MaterialTrader.Ratio("guardian_powercell", "gridresistors"));
        Assert.Null(MaterialTrader.Ratio("iron", "gold"));
    }

    [Fact]
    public void Plan_prefers_the_same_family_and_keeps_what_the_list_needs()
    {
        var plan = MaterialTrader.Plan(
            [("dataminedwake", 2), ("hyperspacetrajectories", 1)],
            new Dictionary<string, int> { ["hyperspacetrajectories"] = 60, ["compactemissionsdata"] = 100, ["adaptiveencryptors"] = 50 });
        Assert.Equal([("dataminedwake", 2)], plan.Missing);
        Assert.DoesNotContain(plan.Trades, t => t.Give == "hyperspacetrajectories");
        Assert.True(plan.IsComplete);
        Assert.Single(plan.Trades);
        Assert.Equal(2, plan.Trades[0].ReceiveCount);

        var tin = MaterialTrader.Plan([("tin", 3)], new Dictionary<string, int> { ["zinc"] = 100, ["niobium"] = 200 });
        var t = Assert.Single(tin.Trades);
        Assert.Equal(("zinc", 18, "tin", 3), (t.Give, t.GiveCount, t.Receive, t.ReceiveCount));
        Assert.False(t.CrossCategory);
    }

    [Fact]
    public void Plan_says_what_cannot_be_traded()
    {
        var plan = MaterialTrader.Plan([("germanium", 2), ("guardian_powercell", 5), ("gold", 1)], new Dictionary<string, int> { ["nickel"] = 30 });
        Assert.Contains(new Shortfall("germanium", 2, ShortReason.NotEnoughToTrade), plan.StillToCollect);
        Assert.Contains(new Shortfall("guardian_powercell", 5, ShortReason.NotTradeable), plan.StillToCollect);
        Assert.Contains(new Shortfall("gold", 1, ShortReason.NotAMaterial), plan.StillToCollect);

        var noCross = MaterialTrader.Plan([("iron", 3)], new Dictionary<string, int> { ["carbon"] = 300 }, crossCategory: false);
        Assert.Empty(noCross.Trades);
        var cross = MaterialTrader.Plan([("iron", 3)], new Dictionary<string, int> { ["carbon"] = 300 });
        Assert.Equal(18, Assert.Single(cross.Trades).GiveCount);
    }

    [Fact]
    public void Needs_add_up_grades_rolls_and_the_experimental()
    {
        var data = EngineeringData.Instance;
        var fsd = data.BlueprintFor("Frame Shift Drive", "FSD_LongRange")!;
        var needs = MaterialTrader.Needs(fsd, 1, 2, 3, data.FindExperimental("special_fsd_heavy"));
        Assert.Contains(("disruptedwakeechoes", 11), needs); // G1 and G2 take one each, three rolls each, and Mass Manager 5
        Assert.Contains(("chemicalprocessors", 3), needs);
        Assert.DoesNotContain(needs, n => n.Symbol == "arsenic"); // that is G5
    }

    [Fact]
    public void Tracker_follows_materials_engineers_and_the_ship()
    {
        var t = new EngineeringTracker();
        Feed(t, """{ "event":"Materials", "Raw":[ { "Name":"iron", "Count":10 } ], "Manufactured":[ { "Name":"chemicalprocessors", "Count":4 } ], "Encoded":[ { "Name":"disruptedwakeechoes", "Count":20 } ] }""");
        Feed(t, """{ "event":"MaterialCollected", "Category":"Raw", "Name":"iron", "Count":3 }""");
        Feed(t, """{ "event":"MaterialTrade", "TraderType":"encoded", "Paid":{ "Material":"disruptedwakeechoes", "Quantity":6 }, "Received":{ "Material":"fsdtelemetry", "Quantity":1 } }""");
        Feed(t, """{ "event":"Synthesis", "Name":"FSD Basic", "Materials":[ { "Name":"iron", "Count":2 } ] }""");
        Feed(t, """{ "event":"MissionCompleted", "MaterialsReward":[ { "Name":"Tin", "Category":"$MICRORESOURCE_CATEGORY_Raw;", "Count":4 } ], "CommodityReward":[ { "Name":"Gold", "Count":1 } ] }""");
        Feed(t, """{ "event":"Loadout", "Ship":"python", "ShipName":"Far Out", "Modules":[ { "Slot":"FrameShiftDrive", "Item":"int_hyperdrive_size5_class5", "Engineering":{ "BlueprintName":"FSD_LongRange", "Level":3, "Quality":0.5 } }, { "Slot":"Armour", "Item":"python_armour_grade1" } ] }""");
        Feed(t, """{ "event":"EngineerCraft", "Slot":"FrameShiftDrive", "Ingredients":[ { "Name":"chemicalprocessors", "Count":1 } ], "Engineer":"Felicity Farseer", "EngineerID":300100, "BlueprintName":"FSD_LongRange", "Level":4, "Quality":0.1, "ApplyExperimentalEffect":"special_fsd_heavy" }""");
        Feed(t, """{ "event":"EngineerProgress", "Engineers":[ { "Engineer":"Felicity Farseer", "EngineerID":300100, "Progress":"Unlocked", "Rank":5 }, { "Engineer":"Liz Ryder", "EngineerID":300080, "Progress":"Known" } ] }""");
        Feed(t, """{ "event":"EngineerProgress", "Engineer":"Liz Ryder", "EngineerID":300080, "Progress":"Invited" }""");
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Deciat", "StarPos":[ 122.625, -0.8125, -47.28125 ] }""");

        Assert.Equal(11, t.Count("iron"));
        Assert.Equal(14, t.Count("disruptedwakeechoes"));
        Assert.Equal(1, t.Count("fsdtelemetry"));
        Assert.Equal(3, t.Count("chemicalprocessors"));
        Assert.Equal(4, t.Count("tin"));
        Assert.False(t.Materials.ContainsKey("gold"));
        Assert.Equal("Far Out", t.ShipName);
        var fsd = t.Modules[0];
        Assert.Equal((4, "special_fsd_heavy"), (fsd.Level, fsd.Experimental));
        Assert.True(t.Engineers[300100].IsUnlocked);
        Assert.Equal("Invited", t.Engineers[300080].Progress);
        Assert.Equal("Deciat", t.System);
        Assert.NotNull(t.Position);
        Assert.Equal(T0, t.MaterialsListed);
    }

    [Fact]
    public void Synthesis_gear_and_on_foot_goods_load()
    {
        var data = EngineeringData.Instance;
        var fsd = data.Synthesis.First(r => r.Name == "FSD Basic");
        Assert.Equal("FSD Injection", fsd.Family);
        Assert.Equal("Basic", fsd.GradeName);
        Assert.NotEmpty(fsd.Cost);

        var maverick = OdysseyItem.Find("utilitysuit_class3")!;
        Assert.Equal("Maverick Suit", maverick.Name);
        Assert.Equal(3, OdysseyItem.ClassOf("utilitysuit_class3"));
        Assert.Equal(7_500_000, maverick.UpgradeCredits(5));
        var g2 = data.UpgradeFor(maverick, 2)!;
        Assert.Contains(g2.Cost, i => i.Symbol == "graphene" && i.Name == "Graphene");
        Assert.NotEmpty(data.ModsFor(maverick));
        Assert.All(data.ModsFor(OdysseyItem.Find("wpn_m_assaultrifle_laser_fauto")!), m => Assert.True(m.Variant is null or "Takada"));

        Assert.Equal(MicroKind.Component, MicroResources.Find("graphene")!.Kind);
        var dweller = data.FindEngineer("The Dweller")!;
        Assert.Contains(dweller.ModuleGrades, m => m.Module == "Power Distributor" && m.MaxGrade == 5);
        Assert.NotEmpty(data.Engineers.First(e => e.OnFoot).ModSymbols);
    }

    [Fact]
    public void Tracker_follows_the_locker_and_gear()
    {
        var t = new EngineeringTracker();
        Feed(t, """{ "timestamp":"2026-11-01T12:00:00Z", "event":"ShipLocker", "Items":[ { "Name":"healthmonitor", "Count":2 } ], "Components":[ { "Name":"graphene", "Count":5 } ], "Consumables":[], "Data":[ { "Name":"manufacturinginstructions", "Count":1 } ] }""");
        Feed(t, """{ "event":"ShipLocker" }""");
        Feed(t, """{ "event":"SuitLoadout", "SuitName":"explorationsuit_class2", "SuitMods":[ "suit_increasedo2capacity" ], "Modules":[ { "ModuleName":"wpn_s_pistol_kinetic_sauto", "Class":1, "WeaponMods":[] } ] }""");
        Feed(t, """{ "event":"UpgradeWeapon", "Name":"wpn_s_pistol_kinetic_sauto", "Class":3, "Cost":100 }""");
        Assert.Equal(5, t.Locker["graphene"]);
        Assert.Equal(2, t.Locker["healthmonitor"]);
        Assert.Equal(2, t.GearGrades["explorationsuit"]);
        Assert.Equal(3, t.GearGrades["wpn_s_pistol_kinetic_sauto"]);
        Assert.Contains("suit_increasedo2capacity", t.GearMods["explorationsuit"]);
    }
}
