using EdVektor.Journal;

namespace EdVektor.Services.Market;

/// <summary>"Tell me when …": a price rule checked against every new market price.</summary>
/// <param name="Symbol">Commodity symbol.</param>
/// <param name="StationBuys">True: a station pays at least <paramref name="Price"/> (sell there). False: sells for at most it (buy there).</param>
/// <param name="MaxDistanceLy">From where you are; 0 for anywhere.</param>
/// <param name="MinQuantity">Demand (selling) or stock (buying) at least this many tonnes.</param>
public sealed record PriceAlert(
    Guid Id, string Symbol, bool StationBuys, long Price, double MaxDistanceLy = 0, long MinQuantity = 1,
    bool LargePadOnly = false, bool IncludeCarriers = false, bool Enabled = true)
{
    public string Describe() =>
        $"{CommodityCatalog.NameOf(Symbol)} {(StationBuys ? "bought for at least" : "sold for at most")} {Price:#,0} CR"
        + (MaxDistanceLy > 0 ? $" within {MaxDistanceLy:#,0.#} ly" : " anywhere")
        + (MinQuantity > 1 ? $", {(StationBuys ? "demand" : "stock")} {MinQuantity:#,0} t+" : "")
        + (LargePadOnly ? ", large pad" : "")
        + (IncludeCarriers ? "" : ", no carriers");

    /// <summary>The market's price when it meets the rule; null otherwise.</summary>
    public (PriceRow Row, long Price, double? DistanceLy)? Match(StoredMarket m, short commodity, (double X, double Y, double Z)? origin,
        (double X, double Y, double Z)? marketPosition)
    {
        if (!Enabled) return null;
        if (!IncludeCarriers && m.IsFleetCarrier) return null;
        if (LargePadOnly && m.Pad != 'L') return null;
        if (m.Row(commodity) is not { } r) return null;
        if (StationBuys ? r.Sell < Price || r.Sell <= 0 || r.Demand < MinQuantity : !r.CanBuy || r.Buy > Price || r.Stock < MinQuantity) return null;
        double? distance = origin is { } o && marketPosition is { } p ? PriceBook.Distance(o, p) : null;
        if (MaxDistanceLy > 0 && (distance is null || distance > MaxDistanceLy)) return null;
        return (r, StationBuys ? r.Sell : r.Buy, distance);
    }
}

/// <summary>A rule met by a market's new prices.</summary>
public sealed record AlertHit(Guid AlertId, string Rule, string Symbol, bool StationBuys, long MarketId, string Station, string System,
    long Price, long Quantity, double? DistanceLy, PriceSource Source, DateTimeOffset PricesFrom, DateTimeOffset At);

/// <summary>
/// Checks every new market price in the book against the alert rules. A rule fires at most once per station per
/// <see cref="Quiet"/>, and only for fresh prices (not old ones a search brings in). <see cref="Fired"/> is the one
/// place a fired alert goes out: the page lists it; voice and pop-ups can listen to it later. Thread-safe.
/// </summary>
public sealed class PriceAlerts : IDisposable
{
    /// <summary>A rule stays quiet this long for the same station.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromHours(1);

    /// <summary>Prices older than this when they arrive do not fire alerts.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromHours(1);

    private readonly PriceBook _book;
    private readonly Func<(double X, double Y, double Z)?> _origin;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _lock = new();
    private readonly Dictionary<(Guid, long), DateTimeOffset> _last = [];
    private List<PriceAlert> _rules = [];

    public PriceAlerts(PriceBook book, Func<(double X, double Y, double Z)?> origin, Func<DateTimeOffset>? now = null)
    {
        _book = book;
        _origin = origin;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        book.MarketChanged += Check;
    }

    /// <summary>A rule was met (on the thread the prices came in on).</summary>
    public event Action<AlertHit>? Fired;

    public IReadOnlyList<PriceAlert> Rules { get { lock (_lock) return _rules; } }

    public void SetRules(IEnumerable<PriceAlert> rules)
    {
        lock (_lock) _rules = [.. rules];
    }

    /// <summary>Checks a market's new prices against the rules.</summary>
    public void Check(StoredMarket m)
    {
        List<PriceAlert> rules;
        lock (_lock) rules = _rules;
        if (rules.Count == 0) return;
        var now = _now();
        if (now - m.Updated > Fresh) return;
        var origin = _origin();
        var position = _book.PositionOf(m.System);
        var hits = new List<AlertHit>();
        foreach (var rule in rules)
        {
            if (_book.Known(rule.Symbol) is not { } commodity) continue;
            if (rule.Match(m, commodity, origin, position) is not { } match) continue;
            lock (_lock)
            {
                if (_last.TryGetValue((rule.Id, m.MarketId), out var last) && now - last < Quiet) continue;
                _last[(rule.Id, m.MarketId)] = now;
            }
            hits.Add(new AlertHit(rule.Id, rule.Describe(), rule.Symbol, rule.StationBuys, m.MarketId, m.Station, m.System, match.Price,
                rule.StationBuys ? match.Row.Demand : match.Row.Stock, match.DistanceLy, m.Source, m.Updated, now));
        }
        foreach (var h in hits) Fired?.Invoke(h);
    }

    /// <summary>Markets that meet the rule now, from every price kept (best price first).</summary>
    public List<Offer> MatchesNow(PriceAlert rule, TimeSpan? maxAge = null)
    {
        var offers = _book.Find(new OfferQuery(rule.Symbol, !rule.StationBuys, _origin(), rule.MaxDistanceLy, rule.MinQuantity,
            rule.LargePadOnly, rule.IncludeCarriers, maxAge));
        return [.. offers.Where(o => rule.StationBuys ? o.Row.Sell >= rule.Price : o.Row.Buy <= rule.Price)];
    }

    public void Dispose() => _book.MarketChanged -= Check;
}
