using System.Globalization;
using EdVektor.App.Controls;
using EdVektor.App.Services;
using EdVektor.Journal.Factions;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Commander › Factions › Powerplay: your power, rank and merits; merits this Powerplay week, per day over the last 30
/// days and per system; and the Powerplay of the system you are in.
/// </summary>
public sealed class PowerplayViewModel : ObservableObject
{
    private const int ChartDays = 30;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly FactionsService _service;

    public PowerplayViewModel(FactionsService service)
    {
        _service = service;
        service.Changed += Rebuild;
        Rebuild();
    }

    public bool IsLoading => !_service.IsReady;
    public bool IsPledged { get; private set; }
    public bool IsNotPledged => !IsLoading && !IsPledged;

    public string PowerText { get; private set; } = "";
    public string RankText { get; private set; } = "";
    public string MeritsText { get; private set; } = "";
    public string PledgedText { get; private set; } = "";
    public string CycleText { get; private set; } = "";
    public string CycleDetail { get; private set; } = "";
    public string DayText { get; private set; } = "";
    public string WeekText { get; private set; } = "";

    public IReadOnlyList<ChartBar> Bars { get; private set; } = [];
    public bool HasMerits { get; private set; }
    public bool HasNoMerits => !IsLoading && !HasMerits;
    public string ChartText { get; private set; } = "";

    public IReadOnlyList<MeritSystemRow> BySystem { get; private set; } = [];
    public bool HasBySystem => BySystem.Count > 0;
    public bool HasNoBySystem => BySystem.Count == 0;

    public string HereName { get; private set; } = "";
    public SystemPowerplay Here { get; private set; } = SystemPowerplay.Empty;
    public bool HasHere { get; private set; }

    private void Rebuild()
    {
        var t = IsLoading ? null : _service.Tracker;
        var now = DateTimeOffset.UtcNow;
        var pledge = t?.Pledge;
        IsPledged = pledge is not null;
        PowerText = pledge?.Power ?? "";
        RankText = pledge is null ? "" : pledge.Rank.ToString(Inv);
        MeritsText = pledge is null ? "" : pledge.Merits.ToString("#,0", Inv);
        PledgedText = pledge is null ? ""
            : pledge.TimePledgedSeconds > 0 ? Duration(pledge.TimePledgedSeconds) : $"since {pledge.Since.ToLocalTime():yyyy-MM-dd}";

        var merits = t?.Merits ?? [];
        var cycle = BgsTime.CycleStart(now);
        var inCycle = merits.Where(m => m.Time >= cycle).ToList();
        CycleText = inCycle.Sum(m => m.Gained).ToString("#,0", Inv);
        var left = cycle.AddDays(7) - now;
        CycleDetail = $"the week ends in {(left.TotalHours >= 24 ? $"{(int)left.TotalDays} d {left.Hours} h" : $"{(int)left.TotalHours} h {left.Minutes} min")}";
        DayText = merits.Where(m => m.Time >= now.AddDays(-1)).Sum(m => m.Gained).ToString("#,0", Inv);
        WeekText = merits.Where(m => m.Time >= now.AddDays(-7)).Sum(m => m.Gained).ToString("#,0", Inv);

        var days = BgsSummary.MeritsPerDay(merits, now.AddDays(-(ChartDays - 1)), now);
        HasMerits = days.Any(d => d.Merits > 0);
        Bars = [.. days.Select((d, i) => new ChartBar(d.Merits,
            // A date every week and on today, never two so close they run together.
            i == days.Count - 1 || (i % 7 == 0 && days.Count - 1 - i >= 4) ? d.Day.ToString("d MMM", Inv) : ""))];
        var total = days.Sum(d => d.Merits);
        ChartText = $"{total:#,0} merits in the last {ChartDays} days (UTC days)";

        BySystem = [.. inCycle.GroupBy(m => m.System ?? "Unknown system")
            .Select(g => new MeritSystemRow(g.Key, g.Sum(m => m.Gained), g.Max(m => m.Time)))
            .OrderByDescending(r => r.Merits)];

        var here = t?.Current;
        HereName = here?.System ?? "";
        Here = new SystemPowerplay(here);
        HasHere = here is not null;
        OnPropertyChanged(string.Empty);
    }

    private static string Duration(long seconds)
    {
        var d = TimeSpan.FromSeconds(seconds);
        return d.TotalDays >= 1 ? $"{(int)d.TotalDays} d {d.Hours} h" : $"{d.Hours} h {d.Minutes} min";
    }
}

/// <summary>Merits earned in one system this Powerplay week.</summary>
public sealed class MeritSystemRow(string system, long merits, DateTimeOffset last)
{
    public string System { get; } = system;
    public long Merits { get; } = merits;
    public string MeritsText { get; } = merits.ToString("#,0", CultureInfo.InvariantCulture);
    public string LastText { get; } = Format.Ago(last);
}
