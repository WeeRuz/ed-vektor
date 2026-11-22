using Avalonia.Threading;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// Economy › Market: the market you last opened (Market.json), every market you have opened before (saved between
/// runs), the hold and your trades. The journal history, Market.json and Cargo.json are read in the background; new
/// lines are followed live. Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class MarketService : IDisposable
{
    private const string StateFile = "markets.json";

    /// <summary>Markets kept between runs (the newest look at each station).</summary>
    public const int MaxSaved = 100;

    private readonly JournalService _journal;
    private int _generation;
    private List<MarketSnapshot> _markets = [];

    public MarketService(JournalService journal)
    {
        _journal = journal;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>The hold, a trade, a market or where you are docked changed (or the history was read).</summary>
    public event Action? Changed;

    /// <summary>False until the journal history has been read.</summary>
    public bool IsReady { get; private set; }

    public TradeTracker Trade { get; private set; } = new();

    /// <summary>Every market you have opened that the app has seen, newest first.</summary>
    public IReadOnlyList<MarketSnapshot> Markets => _markets;

    /// <summary>The market you opened last.</summary>
    public MarketSnapshot? Latest => _markets.Count > 0 ? _markets[0] : null;

    private sealed record Saved(List<MarketSnapshot>? Markets);

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Changed?.Invoke();
        var folder = _journal.Folder;
        Task.Run(() =>
        {
            var tracker = new TradeTracker();
            JournalReplay.History(entries, TradeTracker.Events, tracker.Observe);
            if (CargoFile.Read(folder) is { } cargo) tracker.ApplyCargoFile(cargo.Items, cargo.Timestamp);
            var markets = SavedState.Load<Saved>(StateFile)?.Markets ?? [];
            var merged = Merge(markets, MarketFile.Read(folder), out var added);
            if (added) SavedState.Save(StateFile, new Saved(merged));
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Trade = tracker;
                _markets = merged;
                IsReady = true;
                Changed?.Invoke();
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        var changed = JournalReplay.Live(entries, TradeTracker.Events, Trade.Observe);
        if (entries.Any(e => e.Event == "Market")) ReadMarketSoon(entries.Last(e => e.Event == "Market").Timestamp);
        if (entries.Any(e => e.Event == "Cargo")) ReadCargoSoon();
        if (changed) Changed?.Invoke();
    }

    /// <summary>The game writes Market.json around the Market event: read it in the background, and again shortly if it is older.</summary>
    private void ReadMarketSoon(DateTimeOffset eventTime)
    {
        var folder = _journal.Folder;
        var generation = _generation;
        var markets = _markets;
        Task.Run(async () =>
        {
            MarketSnapshot? market = null;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                market = MarketFile.Read(folder);
                if (market is not null && market.Timestamp >= eventTime.AddSeconds(-2)) break;
                await Task.Delay(400);
            }
            var merged = Merge(markets, market, out var added);
            if (!added) return;
            SavedState.Save(StateFile, new Saved(merged));
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                _markets = Merge(_markets, market, out _);
                Changed?.Invoke();
            });
        });
    }

    /// <summary>A Cargo event without the inventory means Cargo.json has it.</summary>
    private void ReadCargoSoon()
    {
        var folder = _journal.Folder;
        var generation = _generation;
        Task.Run(async () =>
        {
            await Task.Delay(250);
            if (CargoFile.Read(folder) is not { } cargo) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation || !IsReady) return;
                if (Trade.ApplyCargoFile(cargo.Items, cargo.Timestamp)) Changed?.Invoke();
            });
        });
    }

    /// <summary><paramref name="markets"/> with <paramref name="market"/> first (replacing the same station's older look).</summary>
    internal static List<MarketSnapshot> Merge(IReadOnlyList<MarketSnapshot> markets, MarketSnapshot? market, out bool added)
    {
        added = false;
        var list = markets.ToList();
        if (market is null || market.Items.Count == 0) return list;
        var old = list.FirstOrDefault(m => m.MarketId == market.MarketId);
        if (old is not null && old.Timestamp >= market.Timestamp) return list;
        if (old is not null) list.Remove(old);
        list.Insert(0, market);
        list.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));
        if (list.Count > MaxSaved) list.RemoveRange(MaxSaved, list.Count - MaxSaved);
        added = true;
        return list;
    }

    public void Dispose()
    {
        _journal.HistoryLoaded -= OnHistory;
        _journal.LiveEntries -= OnLive;
    }
}
