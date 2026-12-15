using Avalonia;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the Next trade stop overlay shows while you follow a trade route (Market › Send to Navigation): the system
/// with trades you are in, else the next one on the route, and per station in visiting order what to sell and buy
/// there; the station you are docked at is marked. While you are at a trade stop it also names the one after.
/// Hidden when the route has no trades. Layout: Overlays/Layouts/trade-stop.axaml.
/// </summary>
public sealed class TradeStopOverlay : ObservableObject
{
    public const string Key = "trade-stop";

    public static readonly OverlayDefinition Definition = new(Key, "Next trade stop",
        "While you follow a trade route: the station to go to, what to sell and what to buy there, and the stop after it.",
        "trade-stop.axaml", new Point(0.03, 0.60), IconKey: "Icon.Market",
        DefaultModes: [GameMode.Space, GameMode.Supercruise, GameMode.GalaxyMap, GameMode.Docked, GameMode.StationMenu],
        IsEmpty: d => ((TradeStopOverlay)d).HasNoStop, HidesWhenEmpty: true);

    private readonly RouteService _routes;
    private readonly MarketService _market;

    public TradeStopOverlay(RouteService routes, JournalService journal, MarketService market)
    {
        _routes = routes;
        _market = market;
        routes.Changed += Rebuild;
        journal.LiveEntries += entries =>
        {
            if (entries.Any(e => e.Event is "Docked" or "Undocked" or "Location")) Rebuild();
        };
        journal.HistoryLoaded += _ => Rebuild();
        Rebuild();
    }

    public bool HasStop { get; private set; }
    public bool HasNoStop => !HasStop;
    /// <summary>"HERE" while you are in the stop's system, else "NEXT".</summary>
    public string WhereText { get; private set; } = "";
    public bool IsHere { get; private set; }
    public string SystemName { get; private set; } = "";
    public IReadOnlyList<TradeStopStation> Stations { get; private set; } = [];
    /// <summary>"Then: Jake's Memorial · UV Ceti" while you are at a trade stop; empty otherwise.</summary>
    public string ThenText { get; private set; } = "";
    public bool HasThen => ThenText.Length > 0;

    private void Rebuild()
    {
        var stops = _routes.Active.Stops;
        RouteStop? stop = null;
        var here = false;
        if (stops.Any(HasTrade))
        {
            var i = _routes.CurrentIndex;
            if (i >= 0 && i < stops.Count && HasTrade(stops[i])) (stop, here) = (stops[i], true);
            else stop = _routes.Remaining.FirstOrDefault(HasTrade);
        }
        var then = here ? _routes.Remaining.FirstOrDefault(s => HasTrade(s) && !ReferenceEquals(s, stop)) : null;
        var docked = here ? _market.Trade.DockedStation : null;

        HasStop = stop is not null;
        IsHere = here;
        WhereText = here ? "HERE" : "NEXT";
        SystemName = stop?.Name ?? "";
        Stations = [.. TradeStationRow.Of(stop?.Trade).Select(r =>
            new TradeStopStation(r, docked is not null && string.Equals(r.Station, docked, StringComparison.OrdinalIgnoreCase)))];
        ThenText = then is null ? "" : "Then: " + (then.Trade?.FirstOrDefault()?.Station is { Length: > 0 } st ? $"{st} · {then.Name}" : then.Name);
        foreach (var n in new[] { nameof(HasStop), nameof(HasNoStop), nameof(WhereText), nameof(IsHere), nameof(SystemName), nameof(Stations), nameof(ThenText), nameof(HasThen) })
            OnPropertyChanged(n);
    }

    private static bool HasTrade(RouteStop s) => s.Trade is { Count: > 0 };
}

/// <summary>One station of the trade stop, and whether you are docked there.</summary>
public sealed class TradeStopStation(TradeStationRow row, bool docked)
{
    public string Station => row.HasStation ? row.Station : "Station not known";
    public string SellText => row.SellText;
    public string BuyText => row.BuyText;
    public bool HasSell => row.HasSell;
    public bool HasBuy => row.HasBuy;
    public bool IsDocked { get; } = docked;
}
