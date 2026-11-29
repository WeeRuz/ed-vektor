using static EdVektor.Services.AppMissions.ObjectiveKind;

namespace EdVektor.Services.AppMissions;

/// <summary>Every kind of Vektor Mission the board can make up.</summary>
public static class MissionTemplates
{
    private static readonly MissionTempo[] Any = [MissionTempo.Daily, MissionTempo.Weekly, MissionTempo.Timed, MissionTempo.Contract];
    private static readonly MissionTempo[] Long = [MissionTempo.Weekly, MissionTempo.Contract];
    private static readonly MissionTempo[] NotTimed = [MissionTempo.Daily, MissionTempo.Weekly, MissionTempo.Contract];

    private const MissionDifficulty E = MissionDifficulty.Easy, M = MissionDifficulty.Medium, H = MissionDifficulty.Hard, X = MissionDifficulty.Elite;

    private static MissionTemplate T(string key, MissionCategory cat, MissionNeeds needs, MissionDifficulty min, string[] titles,
        string[] briefings, Func<Pick, List<MissionObjective>> make, MissionTempo[]? tempos = null, double weight = 1,
        Func<MissionContext, bool>? fits = null) =>
        new(key, cat, needs, min, titles, briefings, make, tempos ?? Any, weight, fits);

    private const MissionCategory Exp = MissionCategory.Exploration, Car = MissionCategory.Cartography, Bio = MissionCategory.Exobiology,
        Ste = MissionCategory.Stellar, Tra = MissionCategory.Travel, Sur = MissionCategory.Surface, Dat = MissionCategory.DataSales,
        Com = MissionCategory.Commerce;

    private const MissionNeeds Anywhere = MissionNeeds.Anywhere, Odyssey = MissionNeeds.Odyssey, Sell = MissionNeeds.SellPoint,
        Populated = MissionNeeds.Populated;

    public static readonly IReadOnlyList<MissionTemplate> All =
    [
        // ---- Exploration ------------------------------------------------------------------------------------------
        T("ocean", Exp, Anywhere, E, ["Ocean census", "Blue marbles", "Tide watch"],
            ["Our catalogue of ocean worlds has holes in it. Bring back readings from water worlds, wherever the black hides them.",
             "A client collects water worlds the way others collect stamps. Every new one goes on the wall."],
            p => [p.Difficulty >= H ? p.O(DiscoverClass, p.Few(1, 1, 1, 2), "Water world") : p.O(ScanClass, p.Few(1, 1, 2, 3), "Water world")]),
        T("ammonia", Exp, Anywhere, M, ["Ammonia hunt", "Toxic beauty"],
            ["Ammonia worlds are rare and strange, and the Society wants more of them on its charts."],
            p => [p.O(ScanClass, p.Few(1, 1, 1, 2), "Ammonia world")]),
        T("earthlike", Exp, Anywhere, H, ["Second Earth", "Garden world", "Cradle"],
            ["Somewhere out there is a world that looks like home. Find one, and be the first to say so if you can."],
            p => [p.Difficulty == X ? p.O(DiscoverClass, 1, "Earthlike body") : p.O(ScanClass, 1, "Earthlike body")], weight: 0.8),
        T("pioneer", Exp, Anywhere, E, ["First light", "Untrodden", "Blank spaces"],
            ["Nobody has looked at these bodies yet. Be the first name in the log."],
            p => [p.O(DiscoverClass, p.N(10, 25, 60, 120))], weight: 1.3),
        T("terraform", Exp, Anywhere, E, ["Future homes", "Terraforming survey"],
            ["Colonists want candidates: bodies that could, with a few centuries of work, be worth living on."],
            p => [p.O(ScanTerraformable, p.N(2, 4, 8, 15))]),
        T("gasbio", Exp, Anywhere, M, ["Life in the clouds", "Sky plankton"],
            ["Gas giants with life drifting in their clouds. The Institute wants spectra, the stranger the better."],
            p => [p.O(ScanClass, p.Few(1, 1, 2, 3), "Gas giant with water based life")]),
        T("ringed", Exp, Anywhere, E, ["Lord of the rings", "Ring survey"],
            ["Rings make for good charts and better postcards. Scan bodies that wear them."],
            p => [p.O(ScanRinged, p.N(3, 6, 12, 25))]),
        T("metalrich", Exp, Anywhere, E, ["Heavy metal", "Core samples"],
            ["Metal-rich bodies are a miner's dream and a cartographer's footnote. Put them in the footnotes."],
            p => [p.O(ScanClass, p.Few(1, 2, 3, 5), "Metal rich body")]),
        T("airworlds", Exp, Anywhere, E, ["Thin air", "Breathing rocks"],
            ["Landable worlds with an atmosphere are where life likes to hide. Mark them for the biologists."],
            p => [p.O(ScanLandableAtmosphere, p.N(2, 4, 8, 15))]),
        T("fullscan", Exp, Anywhere, E, ["Leave no stone", "Complete picture", "Every last rock"],
            ["Half a survey is no survey. Find every body in the systems you pass through."],
            p => [p.O(FullScan, p.N(3, 6, 12, 25))], weight: 1.2),
        T("bigsystem", Exp, Anywhere, E, ["Crowded sky", "Big family"],
            ["Some systems have bodies by the dozen. Find one big enough to impress the Society."],
            p => [p.O(BigSystem, p.Few(1, 1, 1, 1), threshold: p.By(25, 40, 60, 80))], NotTimed),
        T("bodies", Exp, Anywhere, E, ["Survey run", "Catalogue work", "Busy scanner"],
            ["Plain, honest survey work. Scan bodies, any bodies, and keep the archive growing."],
            p => [p.O(ScanClass, p.N(25, 60, 150, 300))]),

        // ---- Cartography ------------------------------------------------------------------------------------------
        T("efficient", Car, Anywhere, E, ["Probe precision", "Waste not", "Clean sweep"],
            ["The Guild pays for skill, not for probes. Map bodies within the efficiency target."],
            p => [p.O(MapEfficient, p.N(2, 4, 8, 15))], weight: 1.4),
        T("firstmap", Car, Anywhere, E, ["Uncharted surface", "First on the map"],
            ["No probe has touched these surfaces. Be the first to map them."],
            p => [p.O(MapFirst, p.N(2, 5, 10, 20))], weight: 1.2),
        T("mapwater", Car, Anywhere, M, ["Deep blue map", "Ocean floor"],
            ["Water worlds are worth the probes. Map them for the archive."],
            p => [p.O(Map, p.Few(1, 1, 2, 3), "Water world")]),
        T("mapelw", Car, Anywhere, H, ["Home survey", "Green map"],
            ["An Earth-like world, mapped end to end. The Survey Office pays well for these."],
            p => [p.O(Map, 1, "Earthlike body")], weight: 0.7),
        T("mapany", Car, Anywhere, E, ["Probe pilot", "Surface work"],
            ["Probes away. Map whatever the system has to offer."],
            p => [p.O(Map, p.N(3, 6, 12, 25))]),
        T("sweep", Car, Anywhere, H, ["Survey sweep"],
            ["A proper survey: every body found, and the best of them mapped by the book."],
            p => [p.O(FullScan, p.N(4, 6, 10, 15)), p.O(MapEfficient, p.N(3, 4, 6, 10))], Long),

        // ---- Exobiology -------------------------------------------------------------------------------------------
        T("analyse", Bio, Odyssey, E, ["Field biology", "Samples, please", "Green fingers"],
            ["The Institute wants complete samples: three of each, analysed on the spot."],
            p => [p.O(Analyse, p.N(2, 4, 8, 15))], weight: 1.3),
        T("genus", Bio, Odyssey, E, ["Genus hunt", "Specimen order"],
            ["A collector has asked for one genus in particular. Find it, sample it, analyse it."],
            p =>
            {
                var genus = p.By(p.One("Bacterium", "Fungoida", "Stratum", "Tussock"), p.One("Osseus", "Concha", "Frutexa", "Cactoida"),
                    p.One("Clypeus", "Fonticulua", "Tubus", "Aleoida"), p.One("Recepta", "Electricae", "Fumerola", "Clypeus"));
                return [p.O(AnalyseGenus, p.Few(1, 1, 1, 2), genus)];
            }),
        T("genera", Bio, Odyssey, M, ["Tree of life", "Diversity study"],
            ["Variety is the point. Analyse species from as many genera as you can."],
            p => [p.O(Genera, p.Few(2, 3, 4, 5))], NotTimed),
        T("bioplanet", Bio, Anywhere, E, ["Teeming world", "Signs of life"],
            ["Some planets are crowded with life. Find one that lights up the scanner."],
            p => [p.O(BioPlanet, p.Few(1, 1, 1, 2), threshold: p.By(3, 4, 5, 7))]),
        T("bioexpedition", Bio, Odyssey, H, ["Life expedition"],
            ["A full field trip: find a living world, walk it, and bring back analysed samples."],
            p => [p.O(BioPlanet, p.Few(1, 1, 1, 2), threshold: 3), p.O(Footfall, p.N(2, 2, 3, 4)), p.O(Analyse, p.N(3, 3, 5, 8))], Long),
        T("codex", Bio, Anywhere, E, ["New entries", "Footnotes of the galaxy"],
            ["The codex has blank pages for every region. Fill some in."],
            p => [p.O(Codex, p.Few(1, 2, 3, 5))], NotTimed),

        // ---- Stellar ----------------------------------------------------------------------------------------------
        T("neutron", Ste, Anywhere, E, ["Pulsar watch", "Spinning hearts"],
            ["Neutron stars: small, fast and furious. Scan them for the Board."],
            p => [p.O(ScanStar, p.N(1, 2, 4, 8), "neutron")]),
        T("whitedwarf", Ste, Anywhere, E, ["Dying embers", "White dwarf census"],
            ["White dwarfs are the embers of old stars. The Observatory wants them all."],
            p => [p.O(ScanStar, p.N(1, 2, 4, 8), "whitedwarf")]),
        T("blackhole", Ste, Anywhere, M, ["Event horizon", "Light eater"],
            ["Find a black hole and get close enough to scan it. Not too close."],
            p => [p.O(ScanStar, p.Few(1, 1, 2, 3), "blackhole")]),
        T("wolfrayet", Ste, Anywhere, H, ["Stellar wind", "Wolf at the door"],
            ["Wolf-Rayet stars burn bright and die young. Scan one before it is gone (in a million years or so)."],
            p => [p.O(ScanStar, p.Few(1, 1, 1, 1), "wolfrayet")], weight: 0.7),
        T("carbon", Ste, Anywhere, M, ["Soot and fire", "Carbon copy"],
            ["Carbon stars are cool, red and rare. The Society of Strange Stars wants one for its collection."],
            p => [p.O(ScanStar, p.Few(1, 1, 2, 3), "carbon")], weight: 0.7),
        T("browndwarf", Ste, Anywhere, E, ["Failed stars", "Dim lights"],
            ["Brown dwarfs never quite made it as stars. Someone should still write them down."],
            p => [p.O(ScanStar, p.N(2, 4, 8, 15), "browndwarf")]),
        T("giant", Ste, Anywhere, E, ["Giants", "Big and bright"],
            ["Giant stars, swollen and bright. Scan them for the catalogue."],
            p => [p.O(ScanStar, p.Few(1, 2, 3, 5), "giant")]),
        T("census", Ste, Anywhere, H, ["Stellar census"],
            ["The Board wants a sample of the strange: three kinds of exotic star, one log."],
            p =>
            {
                var groups = new[] { "neutron", "whitedwarf", "blackhole", "browndwarf", "giant", "carbon" }
                    .OrderBy(_ => p.Rng.Next()).Take(3).ToList();
                return [.. groups.Select(g => p.O(ScanStar, g is "blackhole" or "carbon" ? 1 : p.Few(1, 1, 2, 2), g))];
            }, Long),

        // ---- Travel -----------------------------------------------------------------------------------------------
        T("jumps", Tra, Anywhere, E, ["Keep moving", "Jump jockey"],
            ["The League counts jumps, not light years. Make them count."],
            p => [p.O(Jumps, p.N(20, 50, 100, 200))]),
        T("distance", Tra, Anywhere, E, ["Long haul", "Mileage", "Light years"],
            ["The Odometer Club pays by the light year. Put some on the clock."],
            p => [p.O(Distance, p.N(400, 1000, 2500, 5000))], weight: 1.2),
        T("longjumps", Tra, Anywhere, M, ["Max range", "Stretch the drive"],
            ["Push the frame shift drive to the edge of what it can do."],
            p =>
            {
                var best = p.Context.BestJump;
                var at = best > 20 ? Math.Floor(best * p.By(0.75, 0.85, 0.9, 0.95)) : p.By(20, 30, 40, 50);
                return [p.O(LongJump, p.N(5, 10, 20, 40), threshold: at)];
            }),
        T("neutronhighway", Tra, Anywhere, E, ["Neutron highway", "Supercharged"],
            ["Ride the jets. Supercharge from neutron stars or white dwarfs and jump far."],
            p => [p.O(NeutronBoost, p.N(3, 8, 20, 40))]),
        T("scoop", Tra, Anywhere, E, ["Fuel run", "Sun dipper"],
            ["Out here fuel comes from stars. Scoop it."],
            p => [p.O(FuelScooped, p.N(60, 150, 400, 900))]),
        T("outward", Tra, Anywhere, E, ["Push the frontier", "Farther out"],
            ["The edge is always a little farther. Go and move it."],
            p => [p.O(Outward, p.N(150, 400, 1000, 2500))], NotTimed),
        T("homeward", Tra, Anywhere, E, ["Long way home", "Homeward bound"],
            ["Every expedition ends. Head for the lights of home."],
            p => [p.O(Homeward, p.N(150, 400, 1000, 2500))], NotTimed, fits: c => c.DistSol > 3000),
        T("jumponium", Tra, Anywhere, M, ["Boost juice", "Jumponium"],
            ["Synthesise FSD injections and see how far a little chemistry gets you."],
            p => [p.O(JumponiumSynthesis, p.Few(1, 1, 2, 3))], NotTimed, weight: 0.6),
        T("grandtour", Tra, Anywhere, H, ["Grand tour"],
            ["Cover the distance, ride the jets, and log a neutron star on the way."],
            p => [p.O(Distance, p.N(800, 1500, 2500, 4000)), p.O(NeutronBoost, p.N(4, 6, 10, 15)), p.O(ScanStar, p.Few(1, 1, 2, 2), "neutron")],
            Long),

        // ---- Surface ----------------------------------------------------------------------------------------------
        T("landings", Sur, Anywhere, E, ["Touch and go", "Wheels down"],
            ["The Landing School grades on touchdowns. Different bodies only: no bouncing."],
            p => [p.O(Landing, p.N(2, 4, 8, 15))]),
        T("highg", Sur, Anywhere, M, ["Heavy landing", "Gravity well"],
            ["Land where the ground pulls hard. Watch your vertical speed."],
            p => [p.O(Landing, p.Few(1, 1, 2, 3), threshold: p.By(1.5, 2, 2.5, 3))], NotTimed),
        T("footfall", Sur, Odyssey, E, ["Boots on the ground", "Footprints"],
            ["Step out of the ship. The Club wants boot prints on many worlds."],
            p => [p.O(Footfall, p.N(2, 4, 8, 15))]),
        T("airlanding", Sur, Odyssey, E, ["Under the sky", "Atmospheric entry"],
            ["Land on a world with an atmosphere and enjoy the view."],
            p => [p.O(LandAtmosphere, p.Few(1, 2, 3, 5))]),
        T("postcard", Sur, Anywhere, E, ["Postcard from the deep", "Wish you were here"],
            ["Take a picture where few have stood. The Lodge pins them all on its wall."],
            p => [p.O(Postcard, 1, p.By("whitedwarf", "neutron", p.One("blackhole", "neutron"), p.One("blackhole", "wolfrayet")))], NotTimed),

        // ---- Data sales -------------------------------------------------------------------------------------------
        T("sellcarto", Dat, Sell, E, ["Cash in", "Data drop"],
            ["The Exchange pays a commission on cartographic data. Sell some."],
            p => [p.O(SellCartographic, p.N(2e6, 8e6, 30e6, 100e6))]),
        T("sellbio", Dat, Sell, E, ["Specimen sale", "Vista day"],
            ["Organic data is worth a fortune to the right buyer. Sell it."],
            p => [p.O(SellOrganic, p.N(5e6, 20e6, 80e6, 250e6))], fits: c => c.Odyssey),

        // ---- Commerce (populated space only) ----------------------------------------------------------------------
        T("trade", Com, Populated, E, ["Buy low", "Market run"],
            ["The Union wants to see a profit. Buy low, sell high."],
            p => [p.O(TradeProfit, p.N(500e3, 2e6, 8e6, 25e6))]),
        T("factionwork", Com, Populated, E, ["Odd jobs", "Faction favours"],
            ["The factions always need a pilot. Do some work for them."],
            p => [p.O(GameMissions, p.N(2, 4, 8, 15))]),
        T("bounty", Com, Populated, M, ["Law and order", "Bounty board"],
            ["The lanes are not safe. Make them safer, for a price."],
            p => [p.O(Bounties, p.N(200e3, 1e6, 4e6, 12e6))]),
        T("stations", Com, Populated, E, ["Port hopper", "Station tour"],
            ["Visit ports. Many of them. The Trade Desk likes its pilots well travelled."],
            p => [p.O(Stations, p.N(3, 5, 10, 20))]),
    ];
}
