using System.Globalization;
using System.Text.RegularExpressions;
using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Journal.Crime;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Commander › Crime: your legal state, the fines and bounties still on you per system and faction, every crime and
/// payment, and the game's crime and smuggling statistics. Built for Law and Disorder (4.5); more follows as the new
/// journal events show up.
/// </summary>
public sealed partial class CrimeViewModel : ObservableObject, IPageTabs
{
    public const string RecordTab = "record";
    public const string FactionsTab = "factions";
    public const string HistoryTab = "history";
    public const string StatisticsTab = "statistics";

    private readonly CrimeService _service;
    private readonly JournalService? _journal;
    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public CrimeViewModel(CrimeService service, JournalService? journal = null, SettingsStore? settings = null)
    {
        _service = service;
        _journal = journal;
        _settings = settings;
        Tabs =
        [
            new(RecordTab, "Record", "Your legal state and the fines and bounties still on you, per system and faction.", Select),
            new(FactionsTab, "Factions", "Every faction and power with a bounty or fine on you, over all systems.", Select),
            new(HistoryTab, "History", "Every crime you committed and every fine or bounty you paid.", Select),
            new(StatisticsTab, "Statistics", "The game's own crime and smuggling statistics.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Crime));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;

        Sort = new ColumnSort<CrimeStandingRow>("crime", Rebuild,
            new("System", r => r.System),
            new("Name", r => r.Name),
            new("Kind", r => r.KindText),
            new("Unconfirmed", r => r.Standing.Unconfirmed, DescendingFirst: true),
            new("Crimes", r => r.Standing.Crimes, DescendingFirst: true),
            new("Fine", r => r.Standing.Fine, DescendingFirst: true),
            new("Bounty", r => r.Standing.Bounty, DescendingFirst: true),
            new("When", r => r.Standing.Last, DescendingFirst: true)).Start("Bounty", descending: true);

        FactionSort = new ColumnSort<JurisdictionRow>("crime-factions", Rebuild,
            new("Name", r => r.Name),
            new("Kind", r => r.KindText),
            new("Crimes", r => r.Standing.Crimes, DescendingFirst: true),
            new("Bounty", r => r.Standing.Bounty, DescendingFirst: true),
            new("Fine", r => r.Standing.Fine, DescendingFirst: true),
            new("Unconfirmed", r => r.Standing.Unconfirmed, DescendingFirst: true),
            new("Systems", r => r.SystemsText),
            new("When", r => r.Standing.Last, DescendingFirst: true)).Start("Bounty", descending: true);

        service.Changed += Rebuild;
        if (journal is not null) journal.ShipChanged += Rebuild;
        Rebuild();
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public bool IsRecordTab => _tab.Key == RecordTab;
    public bool IsFactionsTab => _tab.Key == FactionsTab;
    public bool IsHistoryTab => _tab.Key == HistoryTab;
    public bool IsStatisticsTab => _tab.Key == StatisticsTab;

    public bool IsLoading => !_service.IsReady;

    // ---- Record -------------------------------------------------------------------------------

    public string LegalText { get; private set; } = "";
    public bool IsClean { get; private set; } = true;
    public string WantedHereText { get; private set; } = "";
    public bool IsWantedHere { get; private set; }
    public string HereName { get; private set; } = "";
    public string FinesText { get; private set; } = "";
    public string BountiesText { get; private set; } = "";
    public bool HasFines { get; private set; }
    public bool HasBounties { get; private set; }
    public string UnconfirmedText { get; private set; } = "";
    public bool HasUnconfirmed { get; private set; }
    public string PrisonText { get; private set; } = "";
    public bool IsInPrison { get; private set; }

    public ColumnSort<CrimeStandingRow> Sort { get; }
    public IReadOnlyList<CrimeStandingRow> Standings { get; private set; } = [];
    public bool HasStandings => Standings.Count > 0;
    public bool HasNoStandings => !IsLoading && Standings.Count == 0;

    // ---- Factions ------------------------------------------------------------------------------

    public ColumnSort<JurisdictionRow> FactionSort { get; }
    public IReadOnlyList<JurisdictionRow> Jurisdictions { get; private set; } = [];
    public bool HasJurisdictions => Jurisdictions.Count > 0;
    public bool HasNoJurisdictions => !IsLoading && Jurisdictions.Count == 0;

    // ---- History ------------------------------------------------------------------------------

    public IReadOnlyList<CrimeLogRow> Log { get; private set; } = [];
    public bool HasLog => Log.Count > 0;
    public bool HasNoLog => !IsLoading && Log.Count == 0;

    // ---- Statistics ---------------------------------------------------------------------------

    public IReadOnlyList<CrimeStatRow> CrimeStats { get; private set; } = [];
    public IReadOnlyList<CrimeStatRow> SmugglingStats { get; private set; } = [];
    public bool HasCrimeStats => CrimeStats.Count > 0;
    public bool HasSmugglingStats => SmugglingStats.Count > 0;
    public bool HasNoStats => !IsLoading && CrimeStats.Count == 0 && SmugglingStats.Count == 0;
    public bool HasStats => CrimeStats.Count > 0 || SmugglingStats.Count > 0;
    public string StatsTimeText { get; private set; } = "";

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsRecordTab));
        OnPropertyChanged(nameof(IsFactionsTab));
        OnPropertyChanged(nameof(IsHistoryTab));
        OnPropertyChanged(nameof(IsStatisticsTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Crime)] = tab.Key;
        _settings.Save();
    }

    private void Rebuild()
    {
        var t = IsLoading ? null : _service.Tracker;

        var legal = _journal?.Ship?.LegalState;
        IsClean = legal is null or "Clean";
        LegalText = legal is null ? "Unknown" : Words(legal);
        HereName = t?.System ?? "";
        // 4.5 journals do not say Wanted on arrival, so a bounty on record with a faction or power here counts too.
        var onRecord = t is not null && t.WantedHereBy().Count > 0;
        IsWantedHere = t?.WantedHere == true || onRecord;
        WantedHereText = t?.WantedHere switch
        {
            true => "Wanted here",
            false => "Not wanted here",
            null when onRecord => "Wanted here (bounty on record)",
            null => t?.System is null ? "Not known yet" : "No bounty on record here",
        };
        var fines = t?.OutstandingFines ?? 0;
        var bounties = t?.OutstandingBounties ?? 0;
        HasFines = fines > 0;
        HasBounties = bounties > 0;
        FinesText = Format.Credits(fines);
        BountiesText = Format.Credits(bounties);
        var unconfirmed = t?.OutstandingUnconfirmed ?? 0;
        HasUnconfirmed = unconfirmed > 0;
        UnconfirmedText = HasUnconfirmed ? $"{Format.Credits(unconfirmed)} of it unconfirmed" : "";
        IsInPrison = t?.Prison is not null;
        PrisonText = t?.Prison is { } prison ? "In prison at " + prison : "";
        Standings = t is null ? [] : [.. Sort.Apply(t.Outstanding().Select(s => new CrimeStandingRow(s)))];

        Jurisdictions = t is null ? [] : [.. FactionSort.Apply(t.OutstandingByJurisdiction().Select(j => new JurisdictionRow(j)))];

        var log = new List<CrimeLogRow>();
        if (t is not null)
        {
            log.AddRange(t.Crimes.GroupBy(c => c.CrimeId).Select(g => CrimeLogRow.Of([.. g])));
            log.AddRange(t.Payments.Select(CrimeLogRow.Of));
            log.AddRange(t.Incidents.Select(CrimeLogRow.Of));
        }
        Log = CrimeLogRow.ByDay(log);

        CrimeStats = t is null ? [] : [.. t.CrimeStats.Select(s => new CrimeStatRow(s))];
        SmugglingStats = t is null ? [] : [.. t.SmugglingStats.Select(s => new CrimeStatRow(s))];
        StatsTimeText = t?.StatsTime is { } st ? $"As of {st.ToLocalTime():yyyy-MM-dd HH:mm}" : "";

        OnPropertyChanged(string.Empty);
    }

    /// <summary>"WantedEnemy" → "Wanted enemy".</summary>
    internal static string Words(string s)
    {
        var text = SplitWords().Replace(s.Replace('_', ' '), " $1").Trim();
        return text.Length == 0 ? s : char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..].ToLowerInvariant();
    }

    [GeneratedRegex("(?<=[a-z0-9])([A-Z])")]
    private static partial Regex SplitWords();
}

/// <summary>What is still owed to one jurisdiction in one system.</summary>
public sealed class CrimeStandingRow(CrimeStanding s)
{
    public CrimeStanding Standing { get; } = s;
    public string System { get; } = s.System;
    public string Name { get; } = s.Name.Length > 0 ? s.Name : "—";
    public string KindText { get; } = s.Kind.ToString();
    public bool IsPower { get; } = s.Kind == JurisdictionKind.Power;
    public string CrimesText { get; } = s.Crimes.ToString("#,0", CultureInfo.InvariantCulture);
    public string CrimeTypes { get; } = s.CrimeTypes;
    public string FineText { get; } = s.Fine > 0 ? Format.Credits(s.Fine) : "";
    public string BountyText { get; } = s.Bounty > 0 ? Format.Credits(s.Bounty) : "";
    public string UnconfirmedText { get; } = s.Unconfirmed > 0 ? Format.Credits(s.Unconfirmed) : "";
    public string LastText { get; } = Format.Ago(s.Last);
    public string LastTip { get; } = $"Last crime {s.Last.ToLocalTime():yyyy-MM-dd HH:mm}";
}

/// <summary>What is still owed to one faction or power.</summary>
public sealed class JurisdictionRow(JurisdictionStanding s)
{
    public JurisdictionStanding Standing { get; } = s;
    public string Name { get; } = s.Name.Length > 0 ? s.Name : "—";
    public string KindText { get; } = s.Kind.ToString();
    public bool IsPower { get; } = s.Kind == JurisdictionKind.Power;
    public bool IsHostile { get; } = s.Hostile;
    public string HostileText { get; } = s.Hostile ? "Hostile" : "";
    public string CrimesText { get; } = s.Crimes.ToString("#,0", CultureInfo.InvariantCulture);
    public string FineText { get; } = s.Fine > 0 ? Format.Credits(s.Fine) : "";
    public string BountyText { get; } = s.Bounty > 0 ? Format.Credits(s.Bounty) : "";
    public string UnconfirmedText { get; } = s.Unconfirmed > 0 ? Format.Credits(s.Unconfirmed) : "";
    public string SystemsText { get; } = string.Join(", ", s.Systems);
    public string LastText { get; } = Format.Ago(s.Last);
    public string LastTip { get; } = $"Last crime {s.Last.ToLocalTime():yyyy-MM-dd HH:mm}";
}

/// <summary>One line of the crime history: a crime, a payment, or being destroyed or taken to prison.</summary>
public sealed class CrimeLogRow
{
    public DateTimeOffset Time { get; init; }
    public string WhenText => Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    public string What { get; init; } = "";
    public string Detail { get; init; } = "";
    public string System { get; init; } = "";
    public string AmountText { get; init; } = "";
    public string StatusText { get; init; } = "";
    public bool IsCrime { get; init; }
    public bool IsPayment { get; init; }
    public bool IsOutstanding { get; init; }
    public bool IsIncident { get; init; }
    public long Bounty { get; init; }
    public long Fine { get; init; }
    public long Paid { get; init; }

    /// <summary>A day's heading row (the date and what happened that day) rather than an event.</summary>
    public bool IsHeader { get; init; }
    public bool IsEvent => !IsHeader;
    public string TimeText => Time.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The rows newest first, with a heading for each day that sums it up.</summary>
    public static IReadOnlyList<CrimeLogRow> ByDay(IEnumerable<CrimeLogRow> rows)
    {
        var list = new List<CrimeLogRow>();
        foreach (var day in rows.OrderByDescending(r => r.Time).GroupBy(r => r.Time.ToLocalTime().Date))
        {
            var crimes = day.Count(r => r.IsCrime);
            var parts = new List<string>();
            if (crimes > 0) parts.Add(crimes == 1 ? "1 crime" : $"{crimes} crimes");
            if (day.Sum(r => r.Bounty) is var b and > 0) parts.Add("bounties " + Format.Credits(b));
            if (day.Sum(r => r.Fine) is var f and > 0) parts.Add("fines " + Format.Credits(f));
            if (day.Sum(r => r.Paid) is var p and > 0) parts.Add("paid " + Format.Credits(p));
            if (day.Count(r => r.IsIncident && r.What == "Taken to prison") is var j and > 0) parts.Add(j == 1 ? "prison" : $"prison ×{j}");
            list.Add(new CrimeLogRow
            {
                IsHeader = true,
                Time = day.First().Time,
                What = day.Key.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture),
                Detail = string.Join(" · ", parts),
            });
            list.AddRange(day);
        }
        return list;
    }

    /// <summary>One crime with every jurisdiction that holds it.</summary>
    public static CrimeLogRow Of(IReadOnlyList<CrimeEntry> parts)
    {
        var c = parts[0];
        var amounts = parts.Where(p => p.Bounty > 0 || p.Fine > 0)
            .Select(p => (p.Bounty > 0 ? "Bounty " + Format.Credits(p.Bounty) : "Fine " + Format.Credits(p.Fine))
                         + (parts.Count > 1 ? $" ({p.Kind.ToString().ToLowerInvariant()})" : ""));
        var outstanding = parts.Any(p => p.IsOutstanding);
        return new CrimeLogRow
        {
            Time = c.Time,
            IsCrime = true,
            What = c.CrimeText,
            Detail = string.Join(" · ", new[] { c.Victim }.Concat(parts.Select(p => p.Name)).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct()),
            System = c.System,
            AmountText = string.Join(", ", amounts),
            Bounty = parts.Sum(p => p.Bounty),
            Fine = parts.Sum(p => p.Fine),
            StatusText = outstanding
                ? parts.Any(p => p.IsOutstanding && p.IsUnconfirmed) ? "Unconfirmed" : "Outstanding"
                : c.SettledHow ?? c.Status.ToString(),
            IsOutstanding = outstanding,
        };
    }

    public static CrimeLogRow Of(CrimeIncident i) => new()
    {
        Time = i.Time,
        IsIncident = true,
        What = i.Kind == "Prison" ? "Taken to prison" : "Destroyed",
        Detail = i.Text,
        System = i.System,
    };

    public static CrimeLogRow Of(CrimePayment p) => new()
    {
        Time = p.Time,
        IsPayment = true,
        Paid = p.Amount,
        What = "Paid " + p.Kind.ToLowerInvariant(),
        Detail = p.Faction ?? "All factions",
        System = p.System,
        AmountText = Format.Credits(p.Amount),
    };
}

/// <summary>One number of the game's statistics, with a readable name.</summary>
public sealed class CrimeStatRow(CrimeStat s)
{
    public string Key { get; } = s.Key;
    public string Label { get; } = CrimeStatNames.Label(s.Key);
    public string ValueText { get; } = CrimeStatNames.IsCredits(s.Key) ? Format.Credits(s.Value) : s.Value.ToString("#,0", CultureInfo.InvariantCulture);
}

/// <summary>Readable names for the keys of the Statistics event's Crime and Smuggling groups.</summary>
public static class CrimeStatNames
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Notoriety"] = "Notoriety",
        ["Fines"] = "Fines",
        ["Total_Fines"] = "Fines total",
        ["Bounties_Received"] = "Bounties received",
        ["Total_Bounties"] = "Bounties total",
        ["Highest_Bounty"] = "Highest bounty",
        ["PP2_Fines"] = "Powerplay fines",
        ["PP2_Total_Fines"] = "Powerplay fines total",
        ["PP2_Bounties_Received"] = "Powerplay bounties received",
        ["PP2_Total_Bounties"] = "Powerplay bounties total",
        ["PP2_Highest_Bounty"] = "Highest Powerplay bounty",
        ["pfb_received"] = "Pilots' Federation bounties",
        ["pfb_total"] = "Pilots' Federation bounties total",
        ["pfb_highest"] = "Highest Pilots' Federation bounty",
        ["Total_Cleared_Unclaimed_Bounties"] = "Unconfirmed bounties cleared",
        ["Total_Cleared_Unclaimed_Crimes"] = "Unconfirmed crimes cleared",
        ["Payoff_shipscan_Count"] = "Payoffs at ship scans",
        ["Payoff_shipscan_Total"] = "Payoffs at ship scans total",
        ["Payoff_contact_Count"] = "Payoffs to contacts",
        ["Payoff_contact_Total"] = "Payoffs to contacts total",
        ["Payoff_underworld_Count"] = "Underworld payoffs",
        ["Payoff_underworld_Total"] = "Underworld payoffs total",
        ["Piracy_Demands_Total"] = "Piracy demands",
        ["Piracy_Demands_Trustworthy"] = "Piracy demands kept",
        ["Omnipol_Murdered"] = "Omnipol murdered",
        ["Black_Markets_Traded_With"] = "Black markets traded with",
        ["Black_Markets_Profits"] = "Black market profits",
        ["Resources_Smuggled"] = "Goods smuggled",
        ["Average_Profit"] = "Average profit",
        ["Highest_Single_Transaction"] = "Highest single sale",
        ["stolenGoods_Profits"] = "Stolen goods profits",
        ["stolenGoods_Qty"] = "Stolen goods sold",
        ["stolenGoods_Highest_Single_Transaction"] = "Stolen goods highest sale",
        ["stolenGoods_Highest_ProfitPerItem"] = "Stolen goods best profit per item",
        ["stolenGoods_Average_Profit"] = "Stolen goods average profit",
        ["illegalGoods_Profits"] = "Illegal goods profits",
        ["illegalGoods_Qty"] = "Illegal goods sold",
        ["illegalGoods_Highest_Single_Transaction"] = "Illegal goods highest sale",
        ["illegalGoods_Highest_ProfitPerItem"] = "Illegal goods best profit per item",
        ["illegalGoods_Average_Profit"] = "Illegal goods average profit",
    };

    private static readonly HashSet<string> Counts = new(StringComparer.OrdinalIgnoreCase) { "Piracy_Demands_Total" };

    /// <summary>The readable name; keys the app does not know yet are spelled out from the key.</summary>
    public static string Label(string key) => Names.TryGetValue(key, out var name) ? name : CrimeViewModel.Words(key);

    /// <summary>Whether the number is an amount of credits.</summary>
    public static bool IsCredits(string key) =>
        !Counts.Contains(key)
        && (key.Contains("Total_Fines", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Total_Bounties", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Highest", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Profit", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Value_Stolen", StringComparison.OrdinalIgnoreCase)
            || key.EndsWith("_Total", StringComparison.OrdinalIgnoreCase)
            || key.Equals("pfb_total", StringComparison.OrdinalIgnoreCase));
}
