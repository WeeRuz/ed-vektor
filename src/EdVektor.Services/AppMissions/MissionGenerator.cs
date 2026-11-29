namespace EdVektor.Services.AppMissions;

/// <summary>
/// Makes up Vektor Missions: a template (what to do, who asks, a line of story) is picked to fit where you are, then
/// sized by difficulty and tempo. Weekly and Elite missions get an operation code name. The same random source gives
/// the same missions, so tests (and a board made again) are stable.
/// </summary>
public static class MissionGenerator
{
    /// <summary>The points before tempo: easy 10, medium 25, hard 50, elite 100.</summary>
    public static int BasePoints(MissionDifficulty d) => d switch
    {
        MissionDifficulty.Easy => 10,
        MissionDifficulty.Medium => 25,
        MissionDifficulty.Hard => 50,
        _ => 100,
    };

    /// <summary>Daily ×1, time-limited and contracts ×1.5, weekly ×3.</summary>
    public static double TempoPoints(MissionTempo t) => t switch
    {
        MissionTempo.Weekly => 3,
        MissionTempo.Timed or MissionTempo.Contract => 1.5,
        _ => 1,
    };

    /// <summary>How big the goals are: a day's worth ×1, an hour or two ×0.5, a contract ×2, a week ×3.</summary>
    public static double TempoScale(MissionTempo t) => t switch
    {
        MissionTempo.Timed => 0.5,
        MissionTempo.Contract => 2,
        MissionTempo.Weekly => 3,
        _ => 1,
    };

    /// <summary>A time-limited mission's clock once taken: 1 to 4 hours by difficulty.</summary>
    public static TimeSpan TimedWindow(MissionDifficulty d) => TimeSpan.FromHours(1 + (int)d);

    public static int PointsFor(MissionDifficulty d, MissionTempo t, int objectives)
    {
        var raw = BasePoints(d) * TempoPoints(t) * (1 + 0.3 * Math.Max(0, objectives - 1));
        return (int)Math.Max(5, Math.Round(raw / 5) * 5);
    }

    /// <summary>
    /// A new mission, or null when no template fits. <paramref name="avoid"/> holds the templates already on the board
    /// or taken, so the board stays varied.
    /// </summary>
    public static AppMission? Make(MissionTempo tempo, MissionDifficulty difficulty, MissionContext ctx, Random rng,
        DateTimeOffset now, IReadOnlySet<string> avoid, string id)
    {
        var fits = MissionTemplates.All
            .Where(t => t.MinDifficulty <= difficulty && t.Tempos.Contains(tempo) && ctx.Allows(t.Needs) && (t.Fits?.Invoke(ctx) ?? true))
            .ToList();
        var fresh = fits.Where(t => !avoid.Contains(t.Key)).ToList();
        if (fresh.Count > 0) fits = fresh;
        if (fits.Count == 0) return null;

        // Out in the black the board leans to what an explorer does; in populated space everything is even.
        double Weight(MissionTemplate t) => t.Weight * (ctx.Known && !ctx.Populated && t.Category is MissionCategory.Exploration
            or MissionCategory.Cartography or MissionCategory.Exobiology or MissionCategory.Stellar ? 1.4 : 1);
        var total = fits.Sum(Weight);
        var roll = rng.NextDouble() * total;
        var template = fits[^1];
        foreach (var t in fits)
        {
            roll -= Weight(t);
            if (roll > 0) continue;
            template = t;
            break;
        }

        var pick = new Pick(difficulty, tempo, rng, ctx);
        var objectives = template.Make(pick);
        foreach (var o in objectives) o.Text = MissionText.Line(o.Kind, o.Param, o.Threshold, o.Target);
        var title = tempo == MissionTempo.Weekly || difficulty == MissionDifficulty.Elite
            ? "Operation " + Pick.From(rng, Adjectives) + " " + Pick.From(rng, Nouns)
            : Pick.From(rng, template.Titles);
        return new AppMission
        {
            Id = id,
            Template = template.Key,
            Category = template.Category,
            Difficulty = difficulty,
            Tempo = tempo,
            Needs = template.Needs,
            Title = title,
            Issuer = Pick.From(rng, Issuers[template.Category]),
            Briefing = Pick.From(rng, template.Briefings),
            Objectives = objectives,
            Points = PointsFor(difficulty, tempo, objectives.Count),
            OfferedAt = now,
            Window = tempo == MissionTempo.Timed ? TimedWindow(difficulty) : null,
            State = MissionState.Offered,
        };
    }

    private static readonly Dictionary<MissionCategory, string[]> Issuers = new()
    {
        [MissionCategory.Exploration] = ["Outer Rim Cartographic Society", "Farlight Charting Collective", "Vektor Survey Office", "The Lantern Society"],
        [MissionCategory.Cartography] = ["Deep Orbit Surveyors", "Guild of Probe Pilots", "Vektor Survey Office"],
        [MissionCategory.Exobiology] = ["Panspermia Institute", "Xeno-Archive of Lightfall", "Society for Small Green Things"],
        [MissionCategory.Stellar] = ["Stellar Taxonomy Board", "Society of Strange Stars", "Halo Observatory"],
        [MissionCategory.Travel] = ["Long Haul Pilots' League", "Wayfarers' Lodge", "The Odometer Club"],
        [MissionCategory.Surface] = ["Dust & Boots Club", "Low Pass Landing School", "Wayfarers' Lodge"],
        [MissionCategory.DataSales] = ["Vektor Data Exchange", "Brokerage of Distant Light"],
        [MissionCategory.Commerce] = ["Free Lanes Haulers' Union", "Vektor Trade Desk", "Quiet Ledger Consortium"],
    };

    private static readonly string[] Adjectives =
        ["Silent", "Distant", "Pale", "Burning", "Hollow", "Endless", "Frozen", "Crimson", "Quiet", "Shattered", "Lonely", "Blue",
         "Iron", "Fading", "Wandering", "Bright", "Deep", "Last", "Glass", "Sleeping"];

    private static readonly string[] Nouns =
        ["Tide", "Lantern", "Horizon", "Compass", "Meridian", "Ember", "Orbit", "Halo", "Vector", "Drift", "Beacon", "Comet", "Nebula",
         "Harbour", "Echo", "Mirror", "Atlas", "Spindle", "Wake", "Crown"];
}

/// <summary>Sizes a goal by difficulty and tempo, and picks at random.</summary>
public sealed class Pick(MissionDifficulty difficulty, MissionTempo tempo, Random rng, MissionContext ctx)
{
    public MissionDifficulty Difficulty => difficulty;
    public MissionTempo Tempo => tempo;
    public MissionContext Context => ctx;
    public Random Rng => rng;

    private double ByDifficulty(double easy, double medium, double hard, double elite) => difficulty switch
    {
        MissionDifficulty.Easy => easy,
        MissionDifficulty.Medium => medium,
        MissionDifficulty.Hard => hard,
        _ => elite,
    };

    public T By<T>(T easy, T medium, T hard, T elite) => difficulty switch
    {
        MissionDifficulty.Easy => easy,
        MissionDifficulty.Medium => medium,
        MissionDifficulty.Hard => hard,
        _ => elite,
    };

    /// <summary>A count or amount for a day, sized for the tempo and rounded to a tidy number.</summary>
    public double N(double easy, double medium, double hard, double elite) =>
        Tidy(ByDifficulty(easy, medium, hard, elite) * MissionGenerator.TempoScale(tempo) * (0.85 + rng.NextDouble() * 0.3));

    /// <summary>A count of rare things: grows more slowly with the tempo (a week is not three times the luck).</summary>
    public double Few(double easy, double medium, double hard, double elite) =>
        Math.Max(1, Math.Round(ByDifficulty(easy, medium, hard, elite) * Math.Sqrt(MissionGenerator.TempoScale(tempo))));

    public T One<T>(params T[] items) => From(rng, items);

    public static T From<T>(Random rng, IReadOnlyList<T> items) => items[rng.Next(items.Count)];

    /// <summary>Rounds to 1, 1.5, 2, 2.5, 3, 4, 5, 6, 8 × a power of ten; small counts stay whole.</summary>
    public static double Tidy(double v)
    {
        if (v <= 1) return 1;
        if (v < 10) return Math.Round(v);
        var mag = Math.Pow(10, Math.Floor(Math.Log10(v)));
        var m = v / mag;
        double[] steps = [1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10];
        var best = steps.MinBy(s => Math.Abs(s - m));
        return best * mag;
    }

    public MissionObjective O(ObjectiveKind kind, double target, string? param = null, double threshold = 0) =>
        new() { Kind = kind, Target = target, Param = param, Threshold = threshold };
}

/// <summary>One kind of Vektor Mission.</summary>
/// <param name="Key">Stable name; the board avoids two of the same.</param>
/// <param name="Make">The objectives, sized by the <see cref="Pick"/>.</param>
/// <param name="Fits">Extra rule on where you are (null: anywhere the needs allow).</param>
public sealed record MissionTemplate(string Key, MissionCategory Category, MissionNeeds Needs, MissionDifficulty MinDifficulty,
    string[] Titles, string[] Briefings, Func<Pick, List<MissionObjective>> Make, MissionTempo[] Tempos, double Weight = 1,
    Func<MissionContext, bool>? Fits = null);
