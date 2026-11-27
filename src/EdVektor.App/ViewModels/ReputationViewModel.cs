using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal.Factions;

namespace EdVektor.App.ViewModels;

public enum ReputationSort { Reputation, Name, LastSeen }
public enum ReputationFilter { All, Friends, Enemies }

/// <summary>
/// Commander › Factions › Reputation: your standing with the four superpowers, and with every faction you have met
/// (the reputation the game gave the last time you arrived in one of its systems). Order and filter are saved.
/// </summary>
public sealed class ReputationViewModel : ObservableObject
{
    private readonly FactionsService _service;
    private readonly FactionsPrefs _prefs;

    public ReputationViewModel(FactionsService service, FactionsPrefs prefs)
    {
        _service = service;
        _prefs = prefs;
        Sorts =
        [
            new("Reputation", () => Sort == ReputationSort.Reputation, () => Sort = ReputationSort.Reputation),
            new("Name", () => Sort == ReputationSort.Name, () => Sort = ReputationSort.Name),
            new("Last seen", () => Sort == ReputationSort.LastSeen, () => Sort = ReputationSort.LastSeen),
        ];
        Filters =
        [
            new("All", () => Filter == ReputationFilter.All, () => Filter = ReputationFilter.All),
            new("Friendly", () => Filter == ReputationFilter.Friends, () => Filter = ReputationFilter.Friends),
            new("Unfriendly", () => Filter == ReputationFilter.Enemies, () => Filter = ReputationFilter.Enemies),
        ];
        service.Changed += Rebuild;
        Rebuild();
    }

    public IReadOnlyList<SegmentChoice> Sorts { get; }
    public IReadOnlyList<SegmentChoice> Filters { get; }

    public ReputationSort Sort
    {
        get => _prefs.RepSort;
        set
        {
            if (_prefs.RepSort == value) return;
            _prefs.RepSort = value;
            _prefs.Save();
            Rebuild();
        }
    }

    public ReputationFilter Filter
    {
        get => _prefs.RepFilter;
        set
        {
            if (_prefs.RepFilter == value) return;
            _prefs.RepFilter = value;
            _prefs.Save();
            Rebuild();
        }
    }

    public bool IsLoading => !_service.IsReady;

    public IReadOnlyList<SuperpowerRow> Superpowers { get; private set; } = [];
    public bool HasSuperpowers => Superpowers.Count > 0;
    public bool HasNoSuperpowers => !IsLoading && Superpowers.Count == 0;
    public string SuperpowersText { get; private set; } = "";

    public IReadOnlyList<KnownFactionRow> Factions { get; private set; } = [];
    public bool HasFactions => Factions.Count > 0;
    public bool HasNoFactions => !IsLoading && Factions.Count == 0;
    public string NoFactionsText => Filter == ReputationFilter.All
        ? "No factions met yet. Every faction in a system you arrive in is listed here with your reputation."
        : "No factions in this group.";

    private void Rebuild()
    {
        var t = IsLoading ? null : _service.Tracker;
        var sp = t?.Superpowers;
        Superpowers = sp is null ? [] :
        [
            new("Federation", sp.Federation),
            new("Empire", sp.Empire),
            new("Alliance", sp.Alliance),
            new("Independent", sp.Independent),
        ];
        SuperpowersText = sp is null ? "" : $"As of {sp.Time.ToLocalTime():yyyy-MM-dd HH:mm}";

        var all = (t?.KnownFactions ?? []).ToList();
        IEnumerable<KnownFaction> list = Filter switch
        {
            ReputationFilter.Friends => all.Where(f => f.Reputation >= 35),
            ReputationFilter.Enemies => all.Where(f => f.Reputation <= -35),
            _ => all,
        };
        list = Sort switch
        {
            ReputationSort.Name => list.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase),
            ReputationSort.LastSeen => list.OrderByDescending(f => f.LastSeen),
            _ => list.OrderByDescending(f => f.Reputation ?? double.MinValue).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase),
        };
        Factions = [.. list.Select(f => new KnownFactionRow(f))];
        Filters[0].Count = all.Count;
        Filters[1].Count = all.Count(f => f.Reputation >= 35);
        Filters[2].Count = all.Count(f => f.Reputation <= -35);
        foreach (var s in Sorts) s.Refresh();
        foreach (var f in Filters) f.Refresh();
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>A superpower and your standing with it.</summary>
public sealed class SuperpowerRow(string name, double? value)
{
    public string Name { get; } = name;
    public Rep Reputation { get; } = Rep.Of(value);
}

/// <summary>A faction you have met.</summary>
public sealed class KnownFactionRow(KnownFaction f)
{
    public string Name { get; } = f.Name;
    public string Detail { get; } = string.Join(" · ", new[] { f.Allegiance, f.Government }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public Rep Reputation { get; } = Rep.Of(f.Reputation);
    public string LastSystem { get; } = f.LastSystem;
    public string LastText { get; } = Format.Ago(f.LastSeen);
    public string LastTip { get; } = $"Last seen {f.LastSeen.ToLocalTime():yyyy-MM-dd HH:mm}";
    public string SystemsText { get; } = f.Systems.ToString("#,0", CultureInfo.InvariantCulture);
}
