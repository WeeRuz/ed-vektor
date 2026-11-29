using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>Which systems the history shows.</summary>
public enum HistoryFilter { All, Unsold, Sold, Lost, HighValue }

/// <summary>
/// Exploration › History: every system you have scanned, newest visit first, with what its data is worth and what
/// became of it (unsold, sold, or lost when you died before selling).
/// </summary>
public sealed class HistoryViewModel : ObservableObject
{
    private const string StateFile = "exploration-history.json";

    private readonly ExplorationHistoryService _history;
    private HistoryFilter _filter;

    public HistoryViewModel(ExplorationHistoryService history, SystemViewOption? view = null)
    {
        _history = history;
        _filter = SavedState.Load<Saved>(StateFile)?.Filter ?? HistoryFilter.All;
        Filters =
        [
            new(HistoryFilter.All, "All", this),
            new(HistoryFilter.Unsold, "Unsold", this),
            new(HistoryFilter.Sold, "Sold", this),
            new(HistoryFilter.Lost, "Lost", this),
            new(HistoryFilter.HighValue, "High value", this),
        ];
        Sort = new ColumnSort<HistoryRow>("exploration-history", Rebuild,
            new("System", r => r.Name),
            new("Visit", r => r.System.LastVisit, DescendingFirst: true),
            new("Bodies", r => r.System.ScannedCount, DescendingFirst: true),
            new("Value", r => r.System.Value, DescendingFirst: true),
            new("First", r => r.FirstCount, DescendingFirst: true),
            new("High", r => r.HighValueCount, DescendingFirst: true),
            new("Data", r => (int)r.System.Status));
        history.Changed += Rebuild;
        // The high value threshold changed in Settings.
        if (view is not null) view.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SystemViewOption.HighValue)) Rebuild(); };
        Rebuild();
    }

    private sealed record Saved(HistoryFilter Filter);

    public ObservableCollection<HistoryRow> Systems { get; } = [];

    /// <summary>The column the list is sorted by (click a heading); newest visit first until one is chosen.</summary>
    public ColumnSort<HistoryRow> Sort { get; }
    public IReadOnlyList<HistoryFilterChoice> Filters { get; }

    public HistoryFilter Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value)) return;
            SavedState.Save(StateFile, new Saved(value));
            Rebuild();
        }
    }

    public bool IsLoading => !_history.IsReady;
    public bool HasSystems => Systems.Count > 0;
    public bool HasNone => _history.IsReady && Systems.Count == 0;
    public string SummaryText { get; private set; } = "";
    public string UnsoldText { get; private set; } = "";
    public string NoneText => Filter == HistoryFilter.All ? "No scans yet. Every system you scan shows up here, sold or not." : "No systems here.";

    private void Rebuild()
    {
        var all = _history.Systems.Where(s => s.ScannedCount > 0)
            .Select(s => new HistoryRow(s)).ToList();
        foreach (var f in Filters) f.Count = all.Count(r => Keeps(f.Filter, r));
        Systems.Clear();
        foreach (var r in Sort.Apply(all.Where(r => Keeps(Filter, r)).OrderByDescending(r => r.System.LastVisit))) Systems.Add(r);
        var unsold = all.Where(r => r.System.Status == DataStatus.Unsold).ToList();
        SummaryText = all.Count == 0 ? "" : $"{all.Count:#,0} systems scanned · {all.Sum(r => r.System.ScannedCount):#,0} bodies";
        UnsoldText = unsold.Count == 0 ? "Everything sold" : $"≈ {Format.CreditsShort(unsold.Sum(r => r.System.Value))} unsold in {unsold.Count} {(unsold.Count == 1 ? "system" : "systems")}";
        foreach (var f in Filters) f.Refresh();
        OnPropertyChanged(string.Empty);
    }

    private static bool Keeps(HistoryFilter f, HistoryRow r) => f switch
    {
        HistoryFilter.Unsold => r.System.Status == DataStatus.Unsold,
        HistoryFilter.Sold => r.System.Status == DataStatus.Sold,
        HistoryFilter.Lost => r.System.Status == DataStatus.Lost,
        // Finds still to sell: once sold the system is left out.
        HistoryFilter.HighValue => r.HighValueCount > 0 && r.System.Status != DataStatus.Sold,
        _ => true,
    };
}

/// <summary>One of the history's filters, with how many systems it holds.</summary>
public sealed class HistoryFilterChoice(HistoryFilter filter, string label, HistoryViewModel owner) : ObservableObject
{
    public HistoryFilter Filter { get; } = filter;
    public int Count { get; set; }
    public string Label => $"{label} {Count:#,0}";
    public bool IsActive => owner.Filter == Filter;
    public RelayCommand SelectCommand { get; } = new(() => owner.Filter = filter);

    public void Refresh()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(IsActive));
    }
}

/// <summary>A system in the history.</summary>
public sealed class HistoryRow
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public HistoryRow(SystemScan system)
    {
        System = system;
        var scanned = system.Scanned.ToList();
        FirstCount = scanned.Count(b => b.FirstDiscovery && (b.IsStar || b.IsPlanet));
        var high = scanned.Where(b => b.IsPlanet && b.TotalValue >= SystemViewOption.HighValueAt).ToList();
        HighValueCount = high.Count;
        HighValueTip = string.Join("\n", high.Select(b => $"{Short(b.Name)} · {b.PlanetClass} · ≈ {Format.CreditsShort(b.TotalValue)}"));
    }

    public SystemScan System { get; }
    public string Name => System.Name;
    public int FirstCount { get; }
    public int HighValueCount { get; }
    public string HighValueTip { get; }

    public string VisitedText => System.LastVisit.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public string BodiesText => System.BodyCount is { } n && n > 0 ? $"{System.ScannedCount} / {n}" : System.ScannedCount.ToString(Inv);
    public bool IsComplete => System.BodyCount is { } n && System.ScannedCount >= n;
    public string ValueText => Format.CreditsShort(System.Value);
    public string FirstText => FirstCount > 0 ? FirstCount.ToString(Inv) : "";
    public string HighValueText => HighValueCount > 0 ? HighValueCount.ToString(Inv) : "";
    public bool HasHighValue => HighValueCount > 0;

    public string StatusText => System.Status switch
    {
        DataStatus.Unsold => "UNSOLD",
        DataStatus.Sold => "SOLD",
        DataStatus.Lost => "LOST",
        _ => "",
    };

    public bool IsUnsold => System.Status == DataStatus.Unsold;
    public bool IsSold => System.Status == DataStatus.Sold;
    public bool IsLost => System.Status == DataStatus.Lost;

    public string StatusTip => System.Status switch
    {
        DataStatus.Unsold => "Not sold yet: sell it at Universal Cartographics.",
        DataStatus.Sold => "Sold " + System.SoldAt!.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv),
        DataStatus.Lost => "Lost " + System.LostAt!.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv) + ": you died before selling it.",
        _ => "",
    };

    private string Short(string body) =>
        body.StartsWith(System.Name + " ", StringComparison.OrdinalIgnoreCase) ? body[(System.Name.Length + 1)..] : body;
}
