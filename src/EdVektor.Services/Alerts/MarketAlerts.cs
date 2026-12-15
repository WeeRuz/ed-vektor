using EdVektor.Journal;

namespace EdVektor.Services.Alerts;

/// <summary>
/// Warns when something in the hold is banned in the system you are in (WeeRuz 2026-12-15). What a system bans
/// comes from the stations' prohibited lists in the EDDN commodity feed, so a system no station's list is known for
/// gives no warning.
/// </summary>
public static class MarketAlerts
{
    /// <summary>The alert, or null when nothing aboard is banned in <paramref name="system"/> (or it is not known).</summary>
    public static Alert? IllegalCargo(string? system, IEnumerable<(string Symbol, long Tonnes)> hold, IReadOnlySet<string> banned,
        Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        if (system is null || banned.Count == 0 || !wants(AlertKind.IllegalCargo)) return null;
        var found = hold.Where(h => h.Tonnes > 0 && banned.Contains(Commodity.Symbol(h.Symbol)))
            .GroupBy(h => Commodity.Symbol(h.Symbol))
            .Select(g => (Name: CommodityCatalog.NameOf(g.Key), Tonnes: g.Sum(x => x.Tonnes)))
            .OrderByDescending(x => x.Tonnes).ToList();
        if (found.Count == 0) return null;
        var text = string.Join(" · ", found.Select(f => $"{f.Name} {f.Tonnes:#,0} t")) + ". Sell it on the black market or keep away from scans.";
        var names = found.Count switch
        {
            1 => found[0].Name,
            2 => $"{found[0].Name} and {found[1].Name}",
            _ => $"{found[0].Name}, {found[1].Name} and more",
        };
        return new Alert(AlertKind.IllegalCargo, "Illegal cargo · " + system, text,
            $"Warning. {names} {(found.Count == 1 ? "is" : "are")} illegal in {system}.", AlertTone.Bad,
            $"{found.Sum(f => f.Tonnes):#,0} t", now);
    }
}
