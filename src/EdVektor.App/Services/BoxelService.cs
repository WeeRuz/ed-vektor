using Avalonia.Threading;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// Which boxel systems the game has shown to exist: every system jumped to or set as target in the whole journal, and
/// every system on a route the game plots (NavRoute.json). <c>… d4-40</c> existing means <c>… d4-0</c> to <c>-39</c>
/// do too. Kept in a file as well, since NavRoute.json only holds the last route. Lives on the UI thread.
/// </summary>
public sealed class BoxelService : IDisposable
{
    public const string StateFile = "boxel-proofs.json";

    private readonly JournalService _journal;
    private readonly RouteService _routes;
    private readonly BoxelProofs _proofs = new();
    private int _generation;

    public BoxelService(JournalService journal, RouteService routes)
    {
        _journal = journal;
        _routes = routes;
        if (SavedState.Load<Dictionary<string, int>>(StateFile) is { } saved)
            foreach (var (key, index) in saved) _proofs.Raise(key, index);
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        routes.Changed += OnRoute;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
        OnRoute();
    }

    /// <summary>A boxel grew.</summary>
    public event Action? Changed;

    /// <summary>The highest number of <paramref name="boxel"/> the game has shown, or null.</summary>
    public int? HighestIn(BoxelName boxel) => _proofs.HighestIn(boxel);

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        Task.Run(() =>
        {
            var found = new BoxelProofs();
            JournalReplay.History(entries, BoxelProofs.Events, found.Observe);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                var grew = false;
                foreach (var (key, index) in found.Highest) grew |= _proofs.Raise(key, index);
                if (grew) Grew();
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (JournalReplay.Live(entries, BoxelProofs.Events, _proofs.Observe)) Grew();
    }

    private void OnRoute()
    {
        var grew = false;
        foreach (var stop in _routes.GameRoute.Stops) grew |= _proofs.Add(stop.Name);
        if (grew) Grew();
    }

    private void Grew()
    {
        SavedState.Save(StateFile, new Dictionary<string, int>(_proofs.Highest));
        Perf.Raise(Changed, "Boxel");
    }

    public void Dispose()
    {
        _journal.HistoryLoaded -= OnHistory;
        _journal.LiveEntries -= OnLive;
        _routes.Changed -= OnRoute;
    }
}
