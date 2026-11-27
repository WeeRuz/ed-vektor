using EdVektor.Journal.Carriers;

namespace EdVektor.Services.Alerts;

/// <summary>
/// Makes the fleet carrier alerts: a scheduled jump about to leave (5 minutes, before the pads close), the carrier
/// arrived, and its cooldown over so it can jump again. Each is told once per jump.
/// </summary>
/// <remarks>Not thread-safe; the app calls it on the UI thread.</remarks>
public sealed class CarrierAlerts
{
    /// <summary>A jump this close to departure is told as leaving soon.</summary>
    public static readonly TimeSpan SoonWithin = TimeSpan.FromMinutes(5);

    private readonly HashSet<string> _told = [];

    /// <summary>
    /// The alerts due at <paramref name="now"/> for these carriers. With <paramref name="quiet"/> (the first look after the
    /// history is read) nothing is said, but what is already past is remembered as told.
    /// </summary>
    public List<Alert> Check(IEnumerable<FleetCarrier> carriers, Func<AlertKind, bool> wants, DateTimeOffset now, bool quiet = false)
    {
        var alerts = new List<Alert>();
        foreach (var c in carriers)
        {
            if (c.PendingJump is { Departure: { } departs } p && departs > now && departs - now <= SoonWithin)
            {
                if (_told.Add($"soon|{c.Id}|{departs:O}") && !quiet && wants(AlertKind.CarrierJumpSoon))
                    alerts.Add(Soon(c, p.System, departs - now, now));
            }

            if (c.LastJump is { } j && (j.Arrived ?? j.Departed) is { } from)
            {
                var key = $"{c.Id}|{j.System}|{from:O}";
                var ready = from + CarrierTiming.Cooldown;
                if (_told.Add("arrived|" + key) && !quiet && now - from < TimeSpan.FromMinutes(1) && j.Arrived is not null
                    && wants(AlertKind.CarrierArrived))
                    alerts.Add(Arrived(c, j.System, now));
                if (now >= ready && _told.Add("ready|" + key) && !quiet && now - ready < TimeSpan.FromMinutes(2) && wants(AlertKind.CarrierReady))
                    alerts.Add(Ready(c, j.System, now));
            }
        }
        return alerts;
    }

    internal static Alert Soon(FleetCarrier c, string system, TimeSpan left, DateTimeOffset now)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
        var inText = minutes == 1 ? "1 minute" : $"{minutes} minutes";
        return new Alert(AlertKind.CarrierJumpSoon, $"{c.Title} jumps in {inText}", $"To {system} · lockdown about 3 min before",
            $"Carrier jumps to {system} in {inText}. Lockdown soon.", AlertTone.Warn, null, now);
    }

    internal static Alert Arrived(FleetCarrier c, string system, DateTimeOffset now) =>
        new(AlertKind.CarrierArrived, $"{c.Title} arrived", system, $"Carrier arrived in {system}.", AlertTone.Info, null, now);

    internal static Alert Ready(FleetCarrier c, string system, DateTimeOffset now) =>
        new(AlertKind.CarrierReady, $"{c.Title} ready to jump", $"Cooldown over · in {system}", "Carrier ready to jump again.",
            AlertTone.Good, null, now);
}
