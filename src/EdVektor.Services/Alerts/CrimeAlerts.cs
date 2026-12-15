using System.Globalization;
using EdVektor.Journal.Crime;

namespace EdVektor.Services.Alerts;

/// <summary>
/// Warns when you arrive in a system where you are wanted (WeeRuz 2026-12-15): the game says so (Wanted on the
/// arrival), a faction present there holds a confirmed bounty on you, or the power that controls it does.
/// Told once per arrival.
/// </summary>
/// <remarks>Not thread-safe; the app calls it on the UI thread.</remarks>
public static class CrimeAlerts
{
    /// <summary>The alert for arriving in <see cref="CrimeTracker.System"/>, or null when you are not wanted there.</summary>
    public static Alert? Arrived(CrimeTracker tracker, Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        if (!wants(AlertKind.WantedHere)) return null;
        var by = tracker.WantedHereBy();
        if (by.Count == 0 && tracker.WantedHere != true) return null;
        var system = tracker.System;
        var total = by.Sum(j => j.Bounty);
        var text = by.Count == 0
            ? "The game says you are wanted here"
            : string.Join(" · ", by.Select(j => $"{j.Name} {Credits(j.Bounty)}" + (j.Hostile ? " (hostile)" : "")));
        var names = by.Count == 0 ? "" : " by " + string.Join(" and ", by.Take(2).Select(j => j.Name));
        return new Alert(AlertKind.WantedHere, "Wanted here · " + system, text, $"Warning. Wanted in {system}{names}.",
            AlertTone.Bad, total > 0 ? ShortCredits(total) : null, now);
    }

    private static string Credits(long v) => v.ToString("#,0", CultureInfo.InvariantCulture) + " CR";

    private static string ShortCredits(long v) => v switch
    {
        >= 1_000_000 => (v / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + "M CR",
        >= 1_000 => (v / 1_000d).ToString("0.#", CultureInfo.InvariantCulture) + "K CR",
        _ => v.ToString(CultureInfo.InvariantCulture) + " CR",
    };
}
