using System.Globalization;

namespace EdVektor.Services.Alerts;

/// <summary>
/// Warns of a planet's gravity as you come in to it (WeeRuz 2026-12-05): the game warns only in the glide, which can
/// be too late. Told once per planet as orbital cruise begins: from <see cref="Careful"/> g a "take care", from
/// <see cref="Extreme"/> g "be extremely careful". The planet must have been scanned (its gravity known).
/// </summary>
/// <remarks>Not thread-safe; the app calls it on the UI thread.</remarks>
public sealed class GravityAlerts
{
    public const double Careful = 2.0;
    public const double Extreme = 3.0;

    private string? _last;

    /// <summary>
    /// You are near <paramref name="body"/> (null when near none) with <paramref name="gravityG"/> (null while not
    /// scanned); <paramref name="shortName"/> is how to say it. Returns the alert to give, or null.
    /// </summary>
    public Alert? Near(string? body, string shortName, double? gravityG, Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        if (body is null)
        {
            _last = null;
            return null;
        }
        if (gravityG is not { } g || string.Equals(_last, body, StringComparison.OrdinalIgnoreCase)) return null;
        _last = body;
        if (g < Careful || !wants(AlertKind.HighGravity)) return null;
        var gText = g.ToString("0.0", CultureInfo.InvariantCulture);
        return g >= Extreme
            ? new Alert(AlertKind.HighGravity, "Extreme gravity · " + shortName, "Be extremely careful: brake early, come in shallow",
                $"Warning. {shortName} has {gText} g. Be extremely careful.", AlertTone.Bad, gText + " g", now)
            : new Alert(AlertKind.HighGravity, "High gravity · " + shortName, "Take care on the way down",
                $"Careful. {shortName} has {gText} g.", AlertTone.Warn, gText + " g", now);
    }
}
