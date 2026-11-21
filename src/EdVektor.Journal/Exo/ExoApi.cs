// Exobiology prediction ported from EDEXO by bahuckel (via Elite Nexus's port).
// Required Notice: Copyright (c) 2026 bahuckel (https://bahuckel.com/projects/edexo-compare)
// Licensed under the PolyForm Noncommercial License 1.0.0 with additional permissions; see THIRD-PARTY-NOTICES.md.

namespace EdVektor.Journal.Exo;

/// <summary>
/// Which species a body can carry, and at what chance, the way EDEXO works it out: the matcher (codex conditions,
/// walls and soft fails), the ranking (damped naive Bayes over each species' observed habitat, softmax), then
/// presence (one genus per biological signal, floors, the DSS cap, the commander's samples) and EDEXO's fitted passes.
/// </summary>
public static partial class Exo
{
    /// <summary>Every candidate for the body, best first: the shown ones by chance, then the unlikely ones.</summary>
    public static List<ExoCandidate> Predict(ExoBody body, ExoContext ctx, ExoState state)
    {
        var db = ExoDb.Instance;
        var rows = ExoMatcher.MatchBody(db, body, ctx, state);
        return ExoPresence.RankCandidates(db, body, ctx, state, rows);
    }

    /// <summary>
    /// The colour the species would show here, when EDEXO's colour table can tell: by the star that colours the
    /// body, or by a crust material.
    /// </summary>
    public static string? Colour(ExoSpecies sp, ExoBody b, ExoContext ctx)
    {
        switch (sp.ColourSource)
        {
            case "star":
                if (ExoText.ColourStarClassKey(ctx.ColourStarType) is not { } key) return null;
                foreach (var (k, c) in sp.ColourMap)
                    if (k == key) return c;
                return null;
            case "material":
                foreach (var (m, _) in b.Materials.OrderByDescending(x => x.Percent))
                    foreach (var (k, c) in sp.ColourMap)
                        if (string.Equals(k, m, StringComparison.OrdinalIgnoreCase)) return c;
                return null;
            default:
                return null;
        }
    }

    /// <summary>Expected Vista Genomics payout of the shown candidates: chance × price, ×5 with the first-footfall bonus.</summary>
    public static long ExpectedValue(IEnumerable<ExoCandidate> candidates, bool firstFootfall)
    {
        var db = ExoDb.Instance;
        var k = firstFootfall ? 5.0 : 1.0;
        var sum = candidates.Where(c => !c.Unlikely).Sum(c => (c.Chance ?? 0) * (db.Species[c.Species].Price ?? 0) * k);
        return (long)Math.Round(sum, MidpointRounding.AwayFromZero);
    }
}
