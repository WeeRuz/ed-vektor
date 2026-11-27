using System.Globalization;
using EdVektor.Journal;

namespace EdVektor.Services.Alerts;

/// <summary>
/// Makes the mining alerts (Economy › Mining): a motherlode asteroid, an asteroid that meets one of your targets, and
/// the hold filling up while you mine.
/// </summary>
public static class MiningAlerts
{
    public static List<Alert> From(IReadOnlyList<MiningNotice> notices, Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        var alerts = new List<Alert>();
        foreach (var n in notices)
        {
            switch (n.Kind)
            {
                case MiningNoticeKind.Motherlode when n.Prospect is { Motherlode: { } core } p && wants(AlertKind.MiningMotherlode):
                    alerts.Add(new Alert(AlertKind.MiningMotherlode, "Motherlode · " + core, Where(p, n.Where),
                        $"Motherlode. {core}. Crack it.", AlertTone.Gold, null, now));
                    break;
                case MiningNoticeKind.Prospect when n.Prospect is { } p && wants(AlertKind.MiningProspect):
                    var best = p.Materials.FirstOrDefault();
                    if (best is null) break;
                    var pct = best.Percent.ToString("0", CultureInfo.InvariantCulture);
                    alerts.Add(new Alert(AlertKind.MiningProspect, $"Good asteroid · {best.Name} {pct}%", Where(p, n.Where),
                        $"Good asteroid. {best.Name}, {pct} percent.", AlertTone.Good, null, now));
                    break;
                case MiningNoticeKind.HoldFull when wants(AlertKind.MiningHoldFull):
                    var t = n.Cargo.ToString("#,0", CultureInfo.InvariantCulture);
                    var cap = n.Capacity.ToString("#,0", CultureInfo.InvariantCulture);
                    alerts.Add(new Alert(AlertKind.MiningHoldFull, "Cargo hold full", $"{t} of {cap} t" + (n.Where is { Length: > 0 } w ? " · " + w : ""),
                        $"Cargo hold full. {t} tonnes.", AlertTone.Warn, null, now));
                    break;
            }
        }
        return alerts;
    }

    private static string Where(Prospect p, string? where)
    {
        var content = p.Content switch { ProspectContent.High => "High", ProspectContent.Medium => "Medium", _ => "Low" };
        return $"Material content: {content}" + (where is { Length: > 0 } ? " · " + where : "");
    }
}
