using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// Works out the exobiology predictions ahead of time. A prediction is part of a body's worth and takes tens of
/// milliseconds; done on the UI thread for every planet with biological signals (a whole history of them) the views
/// would stall for seconds. Called from the background, on systems the UI does not see yet; each prediction is kept
/// with its system until something there changes.
/// </summary>
internal static class BioWarmUp
{
    public static void Warm(SystemScan? system)
    {
        if (system is null) return;
        foreach (var b in system.Scanned)
            if (b.IsPlanet && b.BioSignals > 0) _ = b.Prediction;
    }

    public static void Warm(IEnumerable<SystemScan> systems)
    {
        foreach (var s in systems) Warm(s);
    }
}
