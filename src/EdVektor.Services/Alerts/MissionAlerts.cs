using EdVektor.Journal;

namespace EdVektor.Services.Alerts;

/// <summary>
/// Makes the mission alerts: an objective done (go back and hand it in), massacre kills done (one mission, or the whole
/// stack against a faction), and a mission about to expire. Expiry is told once per mission.
/// </summary>
/// <remarks>Not thread-safe; the app calls it on the UI thread.</remarks>
public sealed class MissionAlerts
{
    /// <summary>A mission with less than this left is told as expiring.</summary>
    public static readonly TimeSpan ExpiringWithin = TimeSpan.FromHours(1);

    private readonly HashSet<long> _expiryTold = [];

    /// <summary>What the tracker noticed since the last look, as alerts. One kill that ends a stack gives one alert, not one per mission.</summary>
    public List<Alert> From(IReadOnlyList<MissionNotice> notices, Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        var alerts = new List<Alert>();
        foreach (var n in notices.Where(n => n.Kind == MissionNoticeKind.ObjectiveDone && n.Mission is not null))
        {
            if (!wants(AlertKind.MissionDone)) break;
            alerts.Add(Done(n.Mission!, now));
        }
        if (!wants(AlertKind.MassacreDone)) return alerts;
        var stacks = notices.Where(n => n.Kind == MissionNoticeKind.MassacreStackDone && n.Stack is not null).Select(n => n.Stack!).ToList();
        foreach (var s in stacks) alerts.Add(StackDone(s, now));
        var finished = notices
            .Where(n => n.Kind == MissionNoticeKind.MassacreMissionDone && n.Mission is not null)
            .Select(n => n.Mission!)
            .Where(m => !stacks.Any(s => string.Equals(s.TargetFaction, m.TargetFaction, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        foreach (var group in finished.GroupBy(m => m.TargetFaction ?? "", StringComparer.OrdinalIgnoreCase))
            alerts.Add(MassacreMissionsDone([.. group], now));
        return alerts;
    }

    /// <summary>Missions with less than an hour left that have not been told yet.</summary>
    public List<Alert> Expiring(IEnumerable<Mission> active, Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        var alerts = new List<Alert>();
        foreach (var m in active)
        {
            if (m.Expiry is not { } exp || m.IsDone) continue;
            var left = exp - now;
            if (left <= TimeSpan.Zero || left > ExpiringWithin) continue;
            if (!_expiryTold.Add(m.Id)) continue;
            if (wants(AlertKind.MissionExpiring)) alerts.Add(Expires(m, left, now));
        }
        return alerts;
    }

    internal static Alert Done(Mission m, DateTimeOffset now)
    {
        var where = m.DestinationStation ?? m.SourceStation;
        var system = m.DestinationSystem ?? m.SourceSystem;
        var text = string.Join(" · ", new[] { where, system, m.Faction }.Where(s => !string.IsNullOrEmpty(s)));
        var speech = where is { Length: > 0 } ? $"Mission complete. Hand it in at {where}." : "Mission complete. Go back and hand it in.";
        return new Alert(AlertKind.MissionDone, "Mission complete · " + m.Title, text, speech, AlertTone.Good,
            m.Reward > 0 ? AlertWords.Credits(m.Reward) : null, now);
    }

    internal static Alert StackDone(MassacreStack s, DateTimeOffset now)
    {
        var speech = $"Massacre stack complete. All {s.KillsTotal} kills against {The(s.TargetFaction)} done.";
        var text = $"{s.Missions} {(s.Missions == 1 ? "mission" : "missions")} · {s.Givers.Count} {(s.Givers.Count == 1 ? "faction" : "factions")} to hand in to";
        return new Alert(AlertKind.MassacreDone, "Massacre stack complete · " + s.TargetFaction, text, speech, AlertTone.Gold,
            AlertWords.Credits(s.TotalReward), now);
    }

    internal static Alert MassacreMissionsDone(IReadOnlyList<Mission> missions, DateTimeOffset now)
    {
        var n = missions.Count;
        var target = missions[0].TargetFaction ?? "";
        var title = n == 1 ? "Massacre mission complete" : $"{n} massacre missions complete";
        var text = string.Join(", ", missions.Select(m => m.Faction).Distinct(StringComparer.OrdinalIgnoreCase));
        var speech = n == 1 ? $"Massacre mission complete for {missions[0].Faction}." : $"{n} massacre missions complete.";
        return new Alert(AlertKind.MassacreDone, target.Length > 0 ? $"{title} · {target}" : title, text, speech, AlertTone.Good,
            AlertWords.Credits(missions.Sum(m => m.Reward)), now);
    }

    internal static Alert Expires(Mission m, TimeSpan left, DateTimeOffset now)
    {
        var minutes = Math.Max(1, (int)Math.Round(left.TotalMinutes));
        var inText = minutes >= 60 ? "1 hour" : minutes == 1 ? "1 minute" : $"{minutes} minutes";
        var text = string.Join(" · ", new[] { m.DestinationStation, m.DestinationSystem, m.Faction }.Where(s => !string.IsNullOrEmpty(s)));
        return new Alert(AlertKind.MissionExpiring, $"Expires in {inText} · {m.Title}", text,
            $"Mission expires in {inText}. {m.Title}.", AlertTone.Warn, null, now);
    }

    private static string The(string faction) =>
        faction.StartsWith("the ", StringComparison.OrdinalIgnoreCase) ? faction : faction.Length > 0 ? faction : "the target";
}
