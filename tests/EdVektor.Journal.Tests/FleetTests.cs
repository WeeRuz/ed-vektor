using System.Text.Json;
using EdVektor.Journal.Fleet;

namespace EdVektor.Journal.Tests;

public class FleetTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static bool Feed(FleetTracker t, string json, DateTimeOffset? at = null)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        return t.Observe(e.GetProperty("event").GetString()!, at ?? T0, e);
    }

    private const string Loadout = """
        { "timestamp":"2026-11-17T20:46:40Z", "event":"Loadout", "Ship":"explorer_nx", "ShipID":4, "ShipName":"", "ShipIdent":"WE-19E",
          "HullValue":194861290, "ModulesValue":191475819, "HullHealth":0.954553, "UnladenMass":1217.0, "CargoCapacity":32,
          "MaxJumpRange":78.153389, "FuelCapacity":{ "Main":128.0, "Reserve":1.14 }, "Rebuy":19316855, "Modules":[
          { "Slot":"Armour", "Item":"explorer_nx_armour_grade1", "On":true, "Priority":1, "Health":1.0, "Value":9743064 },
          { "Slot":"MainEngines", "Item":"int_engine_size7_class2", "On":true, "Priority":0, "Health":0.989, "Value":1899597,
            "Engineering":{ "Engineer":"Felicity Farseer", "EngineerID":300100, "BlueprintID":128673666, "BlueprintName":"Engine_Tuned",
              "Level":2, "Quality":0.5, "Modifiers":[
                { "Label":"PowerDraw", "Value":7.1136, "OriginalValue":6.84, "LessIsGood":1 },
                { "Label":"EngineOptPerformance", "Value":110.5, "OriginalValue":100.0, "LessIsGood":0 } ] } },
          { "Slot":"FrameShiftDrive", "Item":"Int_Hyperdrive_Overcharge_Size8_Class5_OverchargeBooster_MkII", "On":true, "Priority":0, "Health":0.97,
            "Value":82042064, "Engineering":{ "Engineer":"Felicity Farseer", "BlueprintName":"FSD_LongRange", "Level":5, "Quality":0.6,
              "ExperimentalEffect":"special_fsd_heavy", "ExperimentalEffect_Localised":"Mass Manager", "Modifiers":[
                { "Label":"FSDOptimalMass", "Value":7333.77, "OriginalValue":4670.0, "LessIsGood":0 } ] } },
          { "Slot":"Slot01_Size6", "Item":"int_fuelscoop_size6_class5", "On":false, "Priority":2, "Health":1.0, "Value":28763610 },
          { "Slot":"TinyHardpoint1", "Item":"hpt_shieldbooster_size0_class5", "On":true, "Priority":0, "Health":1.0, "Value":281000 },
          { "Slot":"PaintJob", "Item":"paintjob_explorer_nx_default", "On":true, "Priority":1, "Health":1.0 }
        ] }
        """;

    [Fact]
    public void Module_and_slot_names_read_like_the_game()
    {
        Assert.Equal("5A Frame Shift Drive (SCO)", Outfitting.NameOf("int_hyperdrive_overcharge_size5_class5"));
        Assert.Equal("3C Fixed Multi-cannon", Outfitting.NameOf("Hpt_MultiCannon_Fixed_Large"));
        Assert.Equal("Lightweight Alloy (Krait Mk II)", Outfitting.NameOf("krait_mkii_armour_grade1"));
        Assert.Equal("5A Frame Shift Drive", Outfitting.NameOf("$int_hyperdrive_size5_class5_name;"));
        Assert.Equal("2D Gimballed Beam Laser", Outfitting.NameOf("hpt_beamlaser_gimbal_medium"));
        Assert.Equal("0A Shield Booster", Outfitting.NameOf("hpt_shieldbooster_size0_class5"));
        Assert.Equal("Advanced Docking Computer", Outfitting.NameOf("int_dockingcomputer_advanced"));
        Assert.Equal("6C Bi-Weave Shield Generator", Outfitting.NameOf("int_shieldgenerator_size6_class3_fast"));
        Assert.Equal("8A Mk II Supercharge Optimised Frame Shift Drive (SCO)", Outfitting.NameOf("int_hyperdrive_overcharge_size8_class5_overchargebooster_mkii"));
        Assert.Equal("Lightweight Alloy (Caspian Explorer)", Outfitting.NameOf("$explorer_nx_armour_grade1_default_name;"));
        Assert.Equal("Military Grade Composite (Krait Mk II)", Outfitting.NameOf("krait_mkii_armour_grade3_somevariant"));
        Assert.Equal("Paint Job", Outfitting.NameOf("paintjob_krait_mkii_lrpo_azure"));
        Assert.Equal("4D Newthing", Outfitting.NameOf("int_newthing_size4_class2"));

        Assert.Equal("Optional 3 (size 6)", Outfitting.SlotName("Slot03_Size6"));
        Assert.Equal("Utility 2", Outfitting.SlotName("TinyHardpoint2"));
        Assert.Equal("Medium hardpoint 1", Outfitting.SlotName("MediumHardpoint1"));
        Assert.Equal("Thrusters", Outfitting.SlotName("MainEngines"));
        Assert.Equal("Sensors", Outfitting.SlotName("Radar"));
        Assert.Equal("Bulkheads", Outfitting.SlotName("Armour"));
        Assert.Equal("Nameplate 1", Outfitting.SlotName("ShipName0"));
        Assert.Equal("Something New 2", Outfitting.SlotName("SomethingNew02"));
        Assert.Equal(SlotKind.Cosmetic, Outfitting.KindOf("Bobble07"));
        Assert.Equal(SlotKind.Core, Outfitting.KindOf("PowerPlant"));

        // Hardpoints, largest first, then utilities, core in game order, optionals by number.
        string[] slots = ["Slot02_Size5", "TinyHardpoint1", "FuelTank", "SmallHardpoint1", "Armour", "HugeHardpoint1", "Slot01_Size6", "Military01"];
        Assert.Equal(["HugeHardpoint1", "SmallHardpoint1", "TinyHardpoint1", "Armour", "FuelTank", "Slot01_Size6", "Slot02_Size5", "Military01"],
            slots.OrderBy(Outfitting.SlotOrder).ToArray());

        Assert.Equal("Caspian Explorer", ShipCatalog.NameOf("Explorer_NX"));
        Assert.Equal("Python Mk II", ShipCatalog.NameOf("python_nx"));
        Assert.Equal("Krait Mk II", ShipCatalog.NameOf("krait_mkii"));
        Assert.Equal("FSD Optimal Mass", Outfitting.SplitCamel("FSDOptimalMass"));
        Assert.True(ShipCatalog.IsNotAShip("TacticalSuit_Class1"));
        Assert.True(ShipCatalog.IsNotAShip("Lander01"));
        Assert.True(ShipCatalog.IsNotAShip("testbuggy"));
        Assert.True(ShipCatalog.IsNotAShip("independent_fighter"));
        Assert.False(ShipCatalog.IsNotAShip("federation_dropship_mkii"));
    }

    [Fact]
    public void Loadout_gives_the_full_build()
    {
        var t = new FleetTracker();
        Feed(t, """{ "event":"Docked", "StationName":"Ratner Landing", "StarSystem":"Praea Euq HQ-L b35-2", "MarketID":4396414211 }""");
        Assert.True(Feed(t, Loadout));
        var s = t.Current!;
        Assert.Equal(4, s.Id);
        Assert.Equal("Caspian Explorer", s.Title);
        Assert.Equal("WE-19E", s.Ident);
        Assert.Equal(194861290 + 191475819, s.TotalValue);
        Assert.Equal(32, s.CargoCapacity);
        Assert.Equal(128, s.FuelMain);
        Assert.Equal(2, s.EngineeredModules);
        Assert.Equal("Ratner Landing", s.Place.Station);
        Assert.Contains("\"Loadout\"", s.LoadoutJson);

        var fsd = s.Modules.Single(m => m.Slot == "FrameShiftDrive");
        Assert.Equal("int_hyperdrive_overcharge_size8_class5_overchargebooster_mkii", fsd.Item);
        Assert.Equal("Mass Manager", fsd.Engineering!.ExperimentalName);
        Assert.Equal(5, fsd.Engineering.Level);
        Assert.Equal(57.0, fsd.Engineering.Modifiers[0].ImprovementPercent!.Value, 0);
        var thrusters = s.Modules.Single(m => m.Slot == "MainEngines").Engineering!;
        Assert.True(thrusters.Modifiers[0].ImprovementPercent < 0); // more power draw is worse
        Assert.False(s.Modules.Single(m => m.Slot == "Slot01_Size6").On);
    }

    [Fact]
    public void Hull_damage_and_repairs_follow_the_ship_you_fly()
    {
        var t = new FleetTracker();
        Feed(t, Loadout);
        Feed(t, """{ "event":"HullDamage", "Health":0.62, "PlayerPilot":true, "Fighter":false }""");
        Assert.Equal(0.62, t.Current!.HullHealth);
        Feed(t, """{ "event":"HullDamage", "Health":0.1, "PlayerPilot":false, "Fighter":true }""");
        Assert.Equal(0.62, t.Current.HullHealth);
        Feed(t, """{ "event":"Repair", "Items":[ "$anaconda_cockpit_name;", "Hull", "Wear" ], "Cost":196432 }""");
        Assert.Equal(1, t.Current.HullHealth);
    }

    [Fact]
    public void Stored_ships_lists_the_rest_and_drops_ships_gone()
    {
        var t = new FleetTracker();
        Feed(t, Loadout);
        Feed(t, """{ "event":"LoadGame", "Ship":"TacticalSuit_Class1", "ShipID":4293000005 }""");
        Feed(t, """{ "event":"LoadGame", "Ship":"Lander01", "Ship_Localised":"Nomad", "ShipID":7 }""");
        Assert.Equal(4, t.CurrentShipId);
        Assert.Single(t.Ships);
        Feed(t, """
            { "event":"StoredShips", "StationName":"Broglie Terminal", "MarketID":3228837888, "StarSystem":"61 Cygni",
              "ShipsHere":[ { "ShipID":7, "ShipType":"python", "Name":"Lugger", "Value":54600000, "Hot":false } ],
              "ShipsRemote":[
                { "ShipID":9, "ShipType":"krait_mkii", "StarSystem":"Brestla", "ShipMarketID":3226643968, "TransferPrice":812000, "TransferTime":4200, "Value":111400000, "Hot":true },
                { "ShipID":11, "ShipType":"mandalay", "InTransit":true, "Value":79600000, "Hot":false } ] }
            """, T0.AddHours(1));
        Assert.Equal(4, t.Ships.Count);
        var python = t.Ships[7];
        Assert.Equal("Lugger", python.Title);
        Assert.Equal("Broglie Terminal", python.Place.Station);
        Assert.Equal(54600000, python.TotalValue);
        var krait = t.Ships[9];
        Assert.Equal("Brestla", krait.Place.System);
        Assert.Null(krait.Place.Station);
        Assert.True(krait.Hot);
        Assert.Equal(812000, krait.TransferPrice);
        Assert.Equal(TimeSpan.FromSeconds(4200), krait.TransferTime);
        Assert.Equal("Broglie Terminal", krait.TransferQuotedAt);
        Assert.True(t.Ships[11].Place.InTransit);
        Assert.Equal("61 Cygni", t.Ships[11].Place.System);

        // Selling one, then a list without the Krait: both go; the ship you fly stays.
        Feed(t, """{ "event":"ShipyardSell", "ShipType":"python", "SellShipID":7, "ShipPrice":40000000, "MarketID":3228837888 }""");
        Feed(t, """{ "event":"StoredShips", "StationName":"Broglie Terminal", "MarketID":3228837888, "StarSystem":"61 Cygni", "ShipsHere":[], "ShipsRemote":[ { "ShipID":11, "ShipType":"mandalay", "InTransit":true, "Value":1 } ] }""");
        Assert.Equal([4, 11], t.Ships.Keys.Order().ToArray());
    }

    [Fact]
    public void Buying_swapping_transferring_and_naming()
    {
        var t = new FleetTracker();
        Feed(t, """{ "event":"Location", "Docked":true, "StationName":"Jameson Memorial", "StarSystem":"Shinrarta Dezhra", "MarketID":128666762 }""");
        Feed(t, Loadout);
        Feed(t, """{ "event":"ShipyardBuy", "ShipType":"mandalay", "ShipPrice":17639220, "StoreOldShip":"Explorer_NX", "StoreShipID":4, "MarketID":128666762 }""");
        Feed(t, """{ "event":"ShipyardNew", "ShipType":"mandalay", "NewShipID":12 }""");
        Assert.Equal(12, t.CurrentShipId);
        Assert.Equal("Jameson Memorial", t.Ships[4].Place.Station);
        Assert.Equal("Mandalay", t.Current!.Title);

        Feed(t, """{ "event":"SetUserShipName", "Ship":"mandalay", "ShipID":12, "UserShipName":"Far Horizon", "UserShipId":"FH-01" }""");
        Assert.Equal("Far Horizon", t.Current.Title);
        Assert.Equal("FH-01", t.Current.Ident);

        Feed(t, """{ "event":"ShipyardSwap", "ShipType":"explorer_nx", "ShipID":4, "StoreOldShip":"Mandalay", "StoreShipID":12, "MarketID":128666762 }""");
        Assert.Equal(4, t.CurrentShipId);
        Assert.Equal("Jameson Memorial", t.Ships[12].Place.Station);

        Feed(t, """{ "event":"Undocked", "StationName":"Jameson Memorial" }""");
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Sol" }""");
        Feed(t, """{ "event":"Docked", "StationName":"Abraham Lincoln", "StarSystem":"Sol", "MarketID":128016640 }""");
        Feed(t, """{ "event":"ShipyardTransfer", "ShipType":"mandalay", "ShipID":12, "System":"Shinrarta Dezhra", "ShipMarketID":128666762, "Distance":47.4, "TransferPrice":96000, "TransferTime":1800, "MarketID":128016640 }""");
        var m = t.Ships[12];
        Assert.True(m.Place.InTransit);
        Assert.Equal("Abraham Lincoln", m.Place.Station);
        Assert.Equal(T0.AddMinutes(30), m.Place.Arrives);

        Feed(t, """{ "event":"SellShipOnRebuy", "ShipType":"mandalay", "System":"Sol", "SellShipId":12, "ShipPrice":1 }""");
        Assert.False(t.Ships.ContainsKey(12));
    }

    [Fact]
    public void Stored_modules_are_listed_stored_retrieved_and_fetched()
    {
        var t = new FleetTracker();
        Feed(t, """{ "event":"Docked", "StationName":"Ratner Landing", "StarSystem":"Praea Euq HQ-L b35-2", "MarketID":4396414211 }""");
        Feed(t, """
            { "event":"StoredModules", "MarketID":4396414211, "StationName":"Ratner Landing", "StarSystem":"Praea Euq HQ-L b35-2", "Items":[
              { "Name":"$explorer_nx_armour_grade1_default_name;", "Name_Localised":"Lightweight Alloys", "StorageSlot":568, "StarSystem":"Ross 248",
                "MarketID":4270697987, "TransferCost":100, "TransferTime":13138, "BuyPrice":0, "Hot":false },
              { "Name":"$int_hyperdrive_size5_class5_name;", "StorageSlot":569, "BuyPrice":5103953, "Hot":false,
                "EngineerModifications":"FSD_LongRange", "Level":5, "Quality":1.0 } ] }
            """);
        Assert.Equal(2, t.StoredModules.Count);
        var away = t.StoredModules[0];
        Assert.Equal("Lightweight Alloy (Caspian Explorer)", away.Name);
        Assert.Equal("Ross 248", away.Place.System);
        Assert.Equal(TimeSpan.FromSeconds(13138), away.TransferTime);
        var here = t.StoredModules[1];
        Assert.Equal("Ratner Landing", here.Place.Station);
        Assert.Equal("FSD_LongRange", here.Blueprint);
        Assert.Null(here.TransferCost);

        Feed(t, """{ "event":"FetchRemoteModule", "StorageSlot":568, "StoredItem":"$explorer_nx_armour_grade1_default_name;", "TransferCost":100, "TransferTime":600 }""");
        Assert.True(t.StoredModules[0].Place.InTransit);
        Assert.Equal(T0.AddMinutes(10), t.StoredModules[0].Place.Arrives);

        Feed(t, """{ "event":"ModuleRetrieve", "MarketID":4396414211, "Slot":"FrameShiftDrive", "RetrievedItem":"$int_hyperdrive_size5_class5_name;", "EngineerModifications":"FSD_LongRange", "Level":5, "Quality":1.0 }""");
        Assert.Single(t.StoredModules);

        Feed(t, """{ "event":"ModuleStore", "MarketID":4396414211, "Slot":"Slot01_Size6", "StoredItem":"$int_fuelscoop_size6_class5_name;", "Hot":false }""");
        Feed(t, """{ "event":"MassModuleStore", "MarketID":4396414211, "Items":[ { "Slot":"Slot02_Size5", "Name":"$int_repairer_size5_class5_name;", "Hot":false } ] }""");
        Assert.Equal(3, t.StoredModules.Count);
        Assert.Equal("6A Fuel Scoop", t.StoredModules[1].Name);
        Assert.Equal("Ratner Landing", t.StoredModules[2].Place.Station);

        Feed(t, """{ "event":"ModuleSellRemote", "StorageSlot":568, "SellItem":"$explorer_nx_armour_grade1_default_name;", "SellPrice":0 }""");
        Assert.Equal(2, t.StoredModules.Count);
    }

    [Fact]
    public void Loadout_links_round_trip()
    {
        var t = new FleetTracker();
        Feed(t, Loadout);
        var json = t.Current!.LoadoutJson!;
        var edsy = LoadoutLinks.Edsy(json)!;
        Assert.StartsWith("https://edsy.org/#/I=", edsy);
        Assert.StartsWith("https://coriolis.io/import?data=", LoadoutLinks.Coriolis(json));
        var back = LoadoutLinks.Decode(edsy["https://edsy.org/#/I=".Length..]);
        using var doc = JsonDocument.Parse(back);
        Assert.Equal(4, doc.RootElement.GetProperty("ShipID").GetInt32());
        Assert.DoesNotContain('\n', back);
        Assert.Null(LoadoutLinks.Encode("""{ "event":"Cargo" }"""));
        Assert.Null(LoadoutLinks.Encode("{"));
    }
}
