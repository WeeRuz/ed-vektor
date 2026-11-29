using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>Which sales the list shows.</summary>
public enum SalesFilter { All, Cartographics, Exobiology }

/// <summary>
/// Commander › Discoveries › Sales: every sale to Universal Cartographics and Vista Genomics, newest first, with what
/// it paid and the bonus. A sale opens to show its systems or species. Filter and open sales are saved between runs.
/// </summary>
public sealed class SalesViewModel : ObservableObject
{
    private const string StateFile = "discoveries-sales.json";

    private readonly DiscoveryLogService _log;
    private readonly HashSet<string> _open;
    private SalesFilter _filter;

    public SalesViewModel(DiscoveryLogService log)
    {
        _log = log;
        var saved = SavedState.Load<Saved>(StateFile);
        _filter = saved?.Filter ?? SalesFilter.All;
        _open = new HashSet<string>(saved?.Open ?? [], StringComparer.Ordinal);
        Filters =
        [
            new("All", () => Filter == SalesFilter.All, () => Filter = SalesFilter.All),
            new("Cartographics", () => Filter == SalesFilter.Cartographics, () => Filter = SalesFilter.Cartographics),
            new("Exobiology", () => Filter == SalesFilter.Exobiology, () => Filter = SalesFilter.Exobiology),
        ];
        Sort = new ColumnSort<SaleRow>("sales", Rebuild,
            new("When", r => r.Sale.Timestamp, DescendingFirst: true),
            new("To", r => r.KindText),
            new("Where", r => r.WhereText),
            new("What", r => r.Items.Count, DescendingFirst: true),
            new("Value", r => r.Sale.BaseValue, DescendingFirst: true),
            new("Bonus", r => r.Sale.Bonus, DescendingFirst: true),
            new("Paid", r => r.Sale.Total, DescendingFirst: true)).Start("When", descending: true);
        log.Changed += Rebuild;
        Rebuild();
    }

    private sealed record Saved(SalesFilter Filter, string[]? Open);

    public ObservableCollection<SaleRow> Sales { get; } = [];
    public IReadOnlyList<SegmentChoice> Filters { get; }

    /// <summary>The column the list is sorted by (click a heading); newest first until one is chosen.</summary>
    public ColumnSort<SaleRow> Sort { get; }

    public SalesFilter Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value)) return;
            Save();
            Rebuild();
        }
    }

    public bool IsLoading => !_log.IsReady;
    public bool HasSales => !IsLoading && Sales.Count > 0;
    public bool HasNone => !IsLoading && Sales.Count == 0;
    public string NoneText => "No sales yet. Every time you sell exploration data or exobiology it shows up here.";

    public string EarnedText { get; private set; } = "";
    public string EarnedDetail { get; private set; } = "";
    public string CartoText { get; private set; } = "";
    public string CartoDetail { get; private set; } = "";
    public string ExoText { get; private set; } = "";
    public string ExoDetail { get; private set; } = "";
    public string BestText { get; private set; } = "";
    public string BestDetail { get; private set; } = "";

    internal void Toggled(SaleRow row)
    {
        if (row.IsOpen) _open.Add(row.Key);
        else _open.Remove(row.Key);
        Save();
    }

    private void Save() => SavedState.Save(StateFile, new Saved(_filter, [.. _open]));

    private void Rebuild()
    {
        Sales.Clear();
        var all = IsLoading ? [] : _log.Log.Sales.ToList();
        var carto = all.Where(s => s.Kind == SaleKind.Cartographics).ToList();
        var exo = all.Where(s => s.Kind == SaleKind.Exobiology).ToList();
        EarnedText = Format.CreditsShort(all.Sum(s => s.Total));
        EarnedDetail = all.Count == 0 ? "Nothing sold yet"
            : $"{all.Count:#,0} {(all.Count == 1 ? "sale" : "sales")} · bonuses {Format.CreditsShort(all.Sum(s => s.Bonus))}";
        CartoText = Format.CreditsShort(carto.Sum(s => s.Total));
        CartoDetail = $"{carto.Sum(s => s.Items.Count):#,0} systems · {carto.Sum(s => s.Items.Sum(i => i.Count)):#,0} bodies";
        ExoText = Format.CreditsShort(exo.Sum(s => s.Total));
        ExoDetail = $"{exo.Sum(s => s.Items.Count):#,0} species · first footfall bonus {Format.CreditsShort(exo.Sum(s => s.Bonus))}";
        var best = all.MaxBy(s => s.Total);
        BestText = best is null ? "" : Format.CreditsShort(best.Total);
        BestDetail = best is null ? "" : $"{best.Timestamp.ToLocalTime():yyyy-MM-dd} · {(best.Kind == SaleKind.Exobiology ? "Vista Genomics" : "Universal Cartographics")}";
        var rows = new List<SaleRow>();
        foreach (var s in all.Where(Keeps).Reverse())
        {
            var row = new SaleRow(s, this);
            if (_open.Contains(row.Key)) row.SetOpen(true);
            rows.Add(row);
        }
        foreach (var row in Sort.Apply(rows)) Sales.Add(row);
        Filters[0].Count = all.Count;
        Filters[1].Count = carto.Count;
        Filters[2].Count = exo.Count;
        foreach (var f in Filters) f.Refresh();
        OnPropertyChanged(string.Empty);
    }

    private bool Keeps(Sale s) => _filter switch
    {
        SalesFilter.Cartographics => s.Kind == SaleKind.Cartographics,
        SalesFilter.Exobiology => s.Kind == SaleKind.Exobiology,
        _ => true,
    };
}

/// <summary>A sale; opens to show what was sold.</summary>
public sealed class SaleRow : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly SalesViewModel _owner;
    private bool _isOpen;

    public SaleRow(Sale sale, SalesViewModel owner)
    {
        Sale = sale;
        _owner = owner;
        Items = [.. sale.Items.Select(i => new SaleItemRow(i, sale.Kind))];
        ToggleCommand = new RelayCommand(() =>
        {
            SetOpen(!_isOpen);
            _owner.Toggled(this);
        });
    }

    public Sale Sale { get; }
    public IReadOnlyList<SaleItemRow> Items { get; }
    public RelayCommand ToggleCommand { get; }

    /// <summary>Stable between runs: the time and kind of the sale.</summary>
    public string Key => $"{Sale.Timestamp.UtcTicks}:{Sale.Kind}";

    public bool IsOpen => _isOpen;
    public string ChevronText => _isOpen ? "▾" : "▸";

    public string WhenText => Sale.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public bool IsExobiology => Sale.Kind == SaleKind.Exobiology;
    public bool IsCartographics => Sale.Kind == SaleKind.Cartographics;
    public string KindText => IsExobiology ? "Vista Genomics" : "Universal Cartographics";
    public string WhereText => (Sale.Station, Sale.System) switch
    {
        ({ } st, { } sys) => $"{st} · {sys}",
        (null, { } sys) => sys,
        ({ } st, null) => st,
        _ => "",
    };
    public string WhatText => IsExobiology
        ? $"{Items.Count} {(Items.Count == 1 ? "species" : "species")}"
        : Sale.Items.Sum(i => i.Count) is var bodies and > 0
            ? $"{Items.Count} {(Items.Count == 1 ? "system" : "systems")} · {bodies:#,0} bodies"
            : $"{Items.Count} {(Items.Count == 1 ? "system" : "systems")}";
    public string BaseText => Format.CreditsShort(Sale.BaseValue);
    public string BonusText => Sale.Bonus > 0 ? "+ " + Format.CreditsShort(Sale.Bonus) : "";
    public string TotalText => Format.CreditsShort(Sale.Total);

    internal void SetOpen(bool open)
    {
        if (_isOpen == open) return;
        _isOpen = open;
        OnPropertyChanged(nameof(IsOpen));
        OnPropertyChanged(nameof(ChevronText));
    }
}

/// <summary>One system or species in a sale.</summary>
public sealed class SaleItemRow(SaleItem item, SaleKind kind)
{
    public string Name { get; } = item.Name;
    public string CountText { get; } = item.Count > 0 ? $"{item.Count} {(item.Count == 1 ? "body" : "bodies")}" : "";
    public string ValueText { get; } = kind == SaleKind.Exobiology ? Format.CreditsShort(item.Value) : "";
    public string BonusText { get; } = item.Bonus > 0 ? "+ " + Format.CreditsShort(item.Bonus) : "";
    public bool IsSpecies { get; } = kind == SaleKind.Exobiology;
}
