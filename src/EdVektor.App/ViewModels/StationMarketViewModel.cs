using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>Which commodities the market list shows.</summary>
public enum MarketFilter { All, Buy, Sell, Hold }

/// <summary>What the market list is ordered by.</summary>
public enum MarketSort { Category, Name, Buy, Stock, Sell, Demand, Average, Hold }

/// <summary>
/// Economy › Market › Station: the market you last opened (or one opened before), its prices against the galactic
/// average, what your hold sells for here and the best buys and sells. Filter, order, search and the market you
/// picked are saved between runs.
/// </summary>
public sealed class StationMarketViewModel : ObservableObject
{
    private const string StateFile = "market-station.json";

    /// <summary>A price this far from the galactic average is worth pointing out.</summary>
    public const double Notable = 0.10;

    private readonly MarketService _market;
    private MarketFilter _filter;
    private MarketSort _sort;
    private bool _descending;
    private string _search;
    private long? _pinnedMarket;
    private MarketChoice? _selected;
    private bool _rebuilding;

    public StationMarketViewModel(MarketService market)
    {
        _market = market;
        var saved = SavedState.Load<Saved>(StateFile);
        _filter = saved?.Filter ?? MarketFilter.All;
        _sort = saved?.Sort ?? MarketSort.Category;
        _descending = saved?.Descending ?? false;
        _search = saved?.Search ?? "";
        _pinnedMarket = saved?.Market;
        Filters =
        [
            new("All", () => Filter == MarketFilter.All, () => Filter = MarketFilter.All),
            new("Buy here", () => Filter == MarketFilter.Buy, () => Filter = MarketFilter.Buy),
            new("Sell here", () => Filter == MarketFilter.Sell, () => Filter = MarketFilter.Sell),
            new("In the hold", () => Filter == MarketFilter.Hold, () => Filter = MarketFilter.Hold),
        ];
        SortCommand = new RelayCommand<string>(key =>
        {
            if (!Enum.TryParse<MarketSort>(key, out var s)) return;
            if (s == _sort) _descending = !_descending;
            else
            {
                _sort = s;
                // Names read A to Z; numbers are most useful biggest first, except what you pay.
                _descending = s is not (MarketSort.Category or MarketSort.Name or MarketSort.Buy);
            }
            Save();
            RebuildRows();
        });
        ClearSearchCommand = new RelayCommand(() => Search = "");
        FollowLatestCommand = new RelayCommand(() =>
        {
            _pinnedMarket = null;
            Save();
            Rebuild();
        });
        HomeCommand = new RelayCommand(() =>
        {
            if (Shown is not { } m || m.MarketId == 0) return;
            _market.SetHome(_market.IsHome(m.MarketId) ? null : new HomeStation(m.MarketId, m.StationName, m.StarSystem));
        });
        market.HomeChanged += RaiseHome;
        market.Changed += Rebuild;
        market.PinsChanged += () => { foreach (var r in Rows) r.Pin?.Refresh(); };
        Rebuild();
    }

    private sealed record Saved(MarketFilter Filter, MarketSort Sort, bool Descending, string? Search, long? Market);

    public IReadOnlyList<SegmentChoice> Filters { get; }
    public RelayCommand<string> SortCommand { get; }
    public RelayCommand ClearSearchCommand { get; }
    public RelayCommand FollowLatestCommand { get; }

    /// <summary>Makes the market shown the home station, or clears it when it already is.</summary>
    public RelayCommand HomeCommand { get; }
    public bool IsHome => Shown is { } m && _market.IsHome(m.MarketId);
    public bool CanBeHome => Shown is { MarketId: not 0 };
    public string HomeButtonText => IsHome ? "Home station ✓" : "Set as home station";
    public string HomeTip => IsHome
        ? "Trade suggestions and the trade route planner work from here, wherever you are. Click to clear"
        : "Trade suggestions and the trade route planner work out their trades from here, even when you are somewhere else";

    /// <summary>How the page gets its prices: only opening the market in the game updates it.</summary>
    public string HelpText =>
        "This page shows the commodity market you opened last. It is not updated by docking alone: the game writes the prices only when you open the commodity market at the station, so open it to see up-to-date prices here. Markets opened earlier, and other commanders' through the EDDN feed, can be picked on the right.";

    private bool _showHelp;

    /// <summary>The longer help under the station name, opened with "?".</summary>
    public bool ShowHelp { get => _showHelp; private set => Set(ref _showHelp, value); }
    public RelayCommand HelpCommand => _helpCommand ??= new RelayCommand(() => ShowHelp = !ShowHelp);
    private RelayCommand? _helpCommand;

    private void RaiseHome()
    {
        OnPropertyChanged(nameof(IsHome));
        OnPropertyChanged(nameof(CanBeHome));
        OnPropertyChanged(nameof(HomeButtonText));
        OnPropertyChanged(nameof(HomeTip));
    }

    public ObservableCollection<MarketChoice> Choices { get; } = [];
    public ObservableCollection<MarketRow> Rows { get; } = [];
    public ObservableCollection<HoldRow> HoldRows { get; } = [];
    public ObservableCollection<DealRow> BestBuys { get; } = [];
    public ObservableCollection<DealRow> BestSells { get; } = [];

    public MarketFilter Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value)) return;
            Save();
            RebuildRows();
        }
    }

    public string Search
    {
        get => _search;
        set
        {
            if (!Set(ref _search, value ?? "")) return;
            OnPropertyChanged(nameof(HasSearch));
            Save();
            RebuildRows();
        }
    }

    public bool HasSearch => _search.Length > 0;

    /// <summary>The market shown. Picking an older one keeps it until you open a new market or go back to the latest.</summary>
    public MarketChoice? Selected
    {
        get => _selected;
        set
        {
            if (_rebuilding || value is null || value == _selected) return;
            _pinnedMarket = value.Follows ? null : value.Market.MarketId;
            Save();
            Rebuild();
        }
    }

    public bool IsLoading => !_market.IsReady;
    public bool HasMarket => !IsLoading && Shown is not null;
    public bool HasNone => !IsLoading && Shown is null;
    public string NoneText =>
        "No market yet. Open the commodity market at any station or carrier and its prices show up here. Every market you open is kept, so you can look back at it later.";

    private MarketSnapshot? Shown => _selected?.Market;

    public string StationText => Shown?.StationName ?? "";
    public string SystemName => Shown?.StarSystem ?? "";
    public string TypeSuffix => Shown is { } m && TypeName(m.StationType) is { Length: > 0 } t ? "  ·  " + t : "";
    public string SystemText => Shown is { } m ? m.StarSystem + (TypeName(m.StationType) is { Length: > 0 } t ? "  ·  " + t : "") : "";
    public bool IsDockedHere => Shown is { } m && _market.Trade.DockedMarketId == m.MarketId;
    public bool IsPinned => _pinnedMarket is not null && _selected is { Follows: false };

    /// <summary>The prices shown came from the EDDN feed or Spansh, not from your own look at the market.</summary>
    public bool IsFromOthers => _selected?.Source is not null;
    public string SourceText => _selected?.Source switch
    {
        EdVektor.Services.Market.PriceSource.Eddn => "FROM EDDN",
        EdVektor.Services.Market.PriceSource.Spansh => "FROM SPANSH",
        _ => "",
    };
    public string SourceTip => "Another commander's look at this market. Open the commodity market in the game for your own, up to date";
    public string AgeText => Shown is { } m ? "Updated " + Format.Ago(m.Timestamp) : "";
    public string AgeTip => Shown is { } m ? m.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "";
    public bool IsOld => Shown is { } m && DateTimeOffset.UtcNow - m.Timestamp > TimeSpan.FromHours(24);
    public string CountsText { get; private set; } = "";

    public bool HasHold => HoldRows.Count > 0;
    public bool HasNoHold => HoldRows.Count == 0;
    public string HoldNoneText { get; private set; } = "";
    public string HoldTotalText { get; private set; } = "";
    public string HoldProfitText { get; private set; } = "";
    public bool HoldProfitGood { get; private set; }
    public bool HoldProfitBad { get; private set; }
    public bool HasHoldProfit => HoldProfitText.Length > 0;
    public bool HasBestBuys => BestBuys.Count > 0;
    public bool HasBestSells => BestSells.Count > 0;
    public bool HasNoDeals => BestBuys.Count == 0 && BestSells.Count == 0;
    public bool HasRows => Rows.Count > 0;
    public bool HasNoRows => HasMarket && Rows.Count == 0;

    public string SortGlyph(MarketSort s) => s == _sort ? (_descending ? " ▼" : " ▲") : "";
    public string CategoryHead => "Category" + SortGlyph(MarketSort.Category);
    public string NameHead => "Commodity" + SortGlyph(MarketSort.Name);
    public string BuyHead => "Buy" + SortGlyph(MarketSort.Buy);
    public string StockHead => "Stock" + SortGlyph(MarketSort.Stock);
    public string SellHead => "Sell" + SortGlyph(MarketSort.Sell);
    public string DemandHead => "Demand" + SortGlyph(MarketSort.Demand);
    public string AverageHead => "Galactic avg" + SortGlyph(MarketSort.Average);
    public string HoldHead => "Hold" + SortGlyph(MarketSort.Hold);

    private void Save() => SavedState.Save(StateFile, new Saved(_filter, _sort, _descending, _search, _pinnedMarket));

    private void Rebuild()
    {
        _rebuilding = true;
        try
        {
            Choices.Clear();
            var markets = IsLoading ? [] : _market.Markets;
            // Docked where the feed (or Spansh) knows newer prices than you do: those come first.
            var fromBook = IsLoading ? null : _market.DockedFromBook;
            if (fromBook is not null && _market.Prices.Get(fromBook.MarketId) is { } stored)
                Choices.Add(new MarketChoice(fromBook, true, true, stored.Source));
            foreach (var m in markets)
                if (m.MarketId != fromBook?.MarketId)
                    Choices.Add(new MarketChoice(m, fromBook is null && m == _market.Latest, _market.Trade.DockedMarketId == m.MarketId));
            // A pinned market gives way when you open a newer look at the same station.
            _selected = Choices.FirstOrDefault(c => c.Market.MarketId == _pinnedMarket) ?? Choices.FirstOrDefault();
            if (_pinnedMarket is not null && _selected?.Follows == true) _pinnedMarket = null;
        }
        finally
        {
            _rebuilding = false;
        }
        OnPropertyChanged(nameof(Selected));
        RaiseHome();
        RebuildHold();
        RebuildDeals();
        RebuildRows();
    }

    private Dictionary<string, CargoItem> HoldBySymbol() =>
        (_market.Trade.Hold ?? []).Where(i => i.Count > 0).ToDictionary(i => i.Symbol, StringComparer.Ordinal);

    private void RebuildHold()
    {
        HoldRows.Clear();
        var hold = _market.Trade.Hold ?? [];
        var prices = Shown?.Items.ToDictionary(i => i.Symbol, StringComparer.Ordinal) ?? [];
        long total = 0, profit = 0;
        var anyPaid = false;
        foreach (var c in hold.Where(i => i.Count > 0).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
        {
            var item = prices.GetValueOrDefault(c.Symbol);
            var paid = _market.Trade.AvgPaid(c.Symbol);
            var row = new HoldRow(c, item, paid);
            HoldRows.Add(row);
            total += row.Value;
            if (row.Profit is { } p) { profit += p; anyPaid = true; }
        }
        var tonnes = hold.Sum(i => i.Count);
        HoldNoneText = _market.Trade.Hold is null
            ? "The journal has not listed your hold yet."
            : "Your hold is empty.";
        HoldTotalText = HoldRows.Count == 0 ? "" : $"{tonnes:#,0} t · sells for {Format.Credits(total)} here";
        HoldProfitText = anyPaid ? (profit >= 0 ? "+" : "−") + Format.Credits(Math.Abs(profit)) + " over what you paid" : "";
        HoldProfitGood = anyPaid && profit > 0;
        HoldProfitBad = anyPaid && profit < 0;
    }

    private void RebuildDeals()
    {
        BestBuys.Clear();
        BestSells.Clear();
        if (Shown is not { } m) return;
        foreach (var i in m.Items.Where(i => i.CanBuy && i.MeanPrice > 0 && i.BuyPrice <= i.MeanPrice * (1 - Notable))
                     .OrderBy(i => (double)i.BuyPrice / i.MeanPrice).Take(5))
            BestBuys.Add(new DealRow(i.Name, Format.Credits(i.BuyPrice), Percent(i.BuyPrice, i.MeanPrice), $"{i.Stock:#,0} t in stock"));
        foreach (var i in m.Items.Where(i => i.CanSell && i.Demand > 0 && i.MeanPrice > 0 && i.SellPrice >= i.MeanPrice * (1 + Notable))
                     .OrderByDescending(i => (double)i.SellPrice / i.MeanPrice).Take(5))
            BestSells.Add(new DealRow(i.Name, Format.Credits(i.SellPrice), Percent(i.SellPrice, i.MeanPrice), $"wants {i.Demand:#,0} t"));
    }

    private void RebuildRows()
    {
        Rows.Clear();
        var hold = HoldBySymbol();
        var items = Shown?.Items ?? [];
        var buy = items.Count(i => i.CanBuy);
        var sell = items.Count(i => i.CanSell);
        var inHold = items.Count(i => hold.ContainsKey(i.Symbol));
        Filters[0].Count = items.Count;
        Filters[1].Count = buy;
        Filters[2].Count = sell;
        Filters[3].Count = inHold;
        foreach (var f in Filters) f.Refresh();
        CountsText = items.Count == 0 ? "" : $"{items.Count} commodities · {buy} for sale · {sell} bought here";

        var q = _search.Trim();
        var shown = items.Where(i => _filter switch
            {
                MarketFilter.Buy => i.CanBuy,
                MarketFilter.Sell => i.CanSell,
                MarketFilter.Hold => hold.ContainsKey(i.Symbol),
                _ => true,
            })
            .Where(i => q.Length == 0 || i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Select(i => new MarketRow(i, hold.GetValueOrDefault(i.Symbol)?.Count ?? 0)
            {
                Pin = Shown is { } m && m.MarketId != 0
                    ? new PinButton(_market, new MarketPin(m.MarketId, m.StationName, m.StarSystem, m.IsFleetCarrier, i.Symbol, !i.CanBuy,
                        i.CanBuy ? i.BuyPrice : i.SellPrice, i.CanBuy ? i.Stock : i.Demand, DateTimeOffset.UtcNow))
                    : null,
            })
            .ToList();
        IEnumerable<MarketRow> ordered = _sort switch
        {
            MarketSort.Name => Order(shown, r => r.Item.Name),
            MarketSort.Buy => Order(shown.Where(r => r.Item.CanBuy), r => r.Item.BuyPrice).Concat(shown.Where(r => !r.Item.CanBuy).OrderBy(r => r.Item.Name)),
            MarketSort.Stock => Order(shown, r => r.Item.Stock),
            MarketSort.Sell => Order(shown, r => r.Item.SellPrice),
            MarketSort.Demand => Order(shown, r => r.Item.Demand),
            MarketSort.Average => Order(shown, r => r.Item.MeanPrice),
            MarketSort.Hold => Order(shown, r => r.InHold),
            _ => _descending
                ? shown.OrderByDescending(r => r.Item.Category, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase)
                : shown.OrderBy(r => r.Item.Category, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase),
        };
        foreach (var r in ordered) Rows.Add(r);
        OnPropertyChanged(string.Empty);
    }

    private IEnumerable<MarketRow> Order<T>(IEnumerable<MarketRow> rows, Func<MarketRow, T> key) =>
        _descending
            ? rows.OrderByDescending(key).ThenBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase)
            : rows.OrderBy(key).ThenBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>"−18 %" / "+24 %" against the galactic average.</summary>
    internal static string Percent(long price, long mean)
    {
        if (mean <= 0 || price <= 0) return "";
        var p = (int)Math.Round(((double)price / mean - 1) * 100);
        return p == 0 ? "±0 %" : (p > 0 ? "+" : "−") + Math.Abs(p).ToString(CultureInfo.InvariantCulture) + " %";
    }

    internal static string TypeName(string type) => type switch
    {
        "" => "",
        "FleetCarrier" => "Fleet carrier",
        "Coriolis" => "Coriolis starport",
        "Orbis" => "Orbis starport",
        "Ocellus" => "Ocellus starport",
        "Bernal" => "Ocellus starport",
        "AsteroidBase" => "Asteroid base",
        "Outpost" => "Outpost",
        "CraterOutpost" => "Planetary outpost",
        "CraterPort" => "Planetary port",
        "OnFootSettlement" => "Settlement",
        "MegaShip" => "Megaship",
        "SurfaceStation" => "Planetary port",
        "StrongholdCarrier" => "Stronghold carrier",
        "DockablePlanetStation" => "Planetary port",
        "PlanetaryConstructionDepot" or "SpaceConstructionDepot" => "Construction site",
        _ => type,
    };
}

/// <summary>A market in the picker.</summary>
/// <param name="follows">The one shown unless you pick another: the latest market, or the station you are docked at.</param>
/// <param name="source">Where prices from others came from; null for your own look.</param>
public sealed class MarketChoice(MarketSnapshot market, bool follows, bool isDocked, EdVektor.Services.Market.PriceSource? source = null)
{
    public MarketSnapshot Market { get; } = market;
    public bool Follows { get; } = follows;
    public EdVektor.Services.Market.PriceSource? Source { get; } = source;
    public string Label => $"{Market.StationName}  ·  {Market.StarSystem}";
    public string Detail =>
        (isDocked ? "Docked here · " : Follows ? "Latest · " : "")
        + (Source switch { EdVektor.Services.Market.PriceSource.Eddn => "EDDN ", EdVektor.Services.Market.PriceSource.Spansh => "Spansh ", _ => "" })
        + Format.Ago(Market.Timestamp);
}

/// <summary>A commodity on the market list.</summary>
public sealed class MarketRow(MarketItem item, long inHold)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public MarketItem Item { get; } = item;
    public PinButton? Pin { get; init; }
    public long InHold { get; } = inHold;
    public string Name => Item.Name;
    public string Category => Item.Category;
    public bool IsRare => Item.Rare;

    public string BuyText => Item.CanBuy ? Item.BuyPrice.ToString("#,0", Inv) : "";
    public string StockText => Item.CanBuy ? Item.Stock.ToString("#,0", Inv) : "";
    public string SellText => Item.CanSell ? Item.SellPrice.ToString("#,0", Inv) : "";
    public string DemandText => Item.CanSell && Item.Demand > 0 ? Item.Demand.ToString("#,0", Inv) : "";
    public string AverageText => Item.MeanPrice > 0 ? Item.MeanPrice.ToString("#,0", Inv) : "";
    public string HoldText => InHold > 0 ? InHold.ToString("#,0", Inv) + " t" : "";

    /// <summary>Sold here well below the galactic average.</summary>
    public bool IsCheap => Item.CanBuy && Item.MeanPrice > 0 && Item.BuyPrice <= Item.MeanPrice * (1 - StationMarketViewModel.Notable);
    /// <summary>Bought here well above the galactic average.</summary>
    public bool IsDear => Item.CanSell && Item.Demand > 0 && Item.MeanPrice > 0 && Item.SellPrice >= Item.MeanPrice * (1 + StationMarketViewModel.Notable);
    /// <summary>You have it aboard and it sells here well below the average.</summary>
    public bool IsPoorSale => InHold > 0 && Item.CanSell && Item.MeanPrice > 0 && Item.SellPrice <= Item.MeanPrice * (1 - StationMarketViewModel.Notable);

    public string BuyTip => Item.CanBuy && Item.MeanPrice > 0
        ? $"{StationMarketViewModel.Percent(Item.BuyPrice, Item.MeanPrice)} against the galactic average" : "";
    public string SellTip => Item.CanSell
        ? (Item.MeanPrice > 0 ? $"{StationMarketViewModel.Percent(Item.SellPrice, Item.MeanPrice)} against the galactic average" : "")
          + (Item.Demand <= 0 ? (Item.MeanPrice > 0 ? ". " : "") + "No demand: the price drops as you sell" : "")
        : "";
    public string StockTip => Bracket(Item.StockBracket, "supply");
    public string DemandTip => Bracket(Item.DemandBracket, "demand");

    private static string Bracket(int b, string what) => b switch
    {
        1 => "Low " + what,
        2 => "Medium " + what,
        3 => "High " + what,
        _ => "",
    };
}

/// <summary>A commodity in the hold and what it sells for at the market shown.</summary>
public sealed class HoldRow
{
    public HoldRow(CargoItem cargo, MarketItem? item, long? paid)
    {
        Name = cargo.Name;
        Count = cargo.Count;
        var price = item is { CanSell: true } ? item.SellPrice : 0;
        Value = price * cargo.Count;
        CountText = cargo.Count.ToString("#,0", CultureInfo.InvariantCulture) + " t";
        PriceText = price > 0 ? Format.Credits(price) : "Not bought here";
        CanSell = price > 0;
        ValueText = price > 0 ? Format.Credits(Value) : "";
        if (price > 0 && paid is { } p && p > 0)
        {
            Profit = (price - p) * cargo.Count;
            ProfitText = (Profit >= 0 ? "+" : "−") + Format.Credits(Math.Abs(Profit.Value));
            ProfitTip = $"You paid {Format.Credits(p)} per tonne on average";
        }
        var notes = new List<string>();
        if (cargo.MissionCount > 0) notes.Add($"{cargo.MissionCount:#,0} t for a mission");
        if (cargo.Stolen > 0) notes.Add($"{cargo.Stolen:#,0} t stolen");
        Note = string.Join(" · ", notes);
    }

    public string Name { get; }
    public long Count { get; }
    public long Value { get; }
    public long? Profit { get; }
    public string CountText { get; }
    public string PriceText { get; }
    public bool CanSell { get; }
    public string ValueText { get; }
    public string ProfitText { get; } = "";
    public string ProfitTip { get; } = "";
    public bool IsGain => Profit > 0;
    public bool IsLoss => Profit < 0;
    public string Note { get; }
    public bool HasNote => Note.Length > 0;
}

/// <summary>A good buy or sell at the market shown.</summary>
public sealed record DealRow(string Name, string PriceText, string PercentText, string Detail);
