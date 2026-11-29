using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Boxels;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>A boxel you have visited every number of (up to its highest logged one), and its size then.</summary>
public sealed record DoneBoxel(int Size, DateTimeOffset When);

/// <summary>
/// Scanners › Boxel › Boxel finder: the boxels with systems logged within a radius of you, nearest first, how many
/// systems each holds at least and how much of it you have visited (<see cref="BoxelFinder"/>). It only reads the
/// radius list; a boxel's whole size comes from the Boxel tab once it is opened there. Stoppable, one search at a time;
/// the form, the search (so a stopped one can go on) and the boxels you completed are saved.
/// </summary>
public sealed class BoxelFinderViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const string StateFile = "boxel-finder.json";

    private readonly Connections _connections;
    private readonly CurrentSystemService _system;
    private readonly ExplorationHistoryService _history;
    private readonly Action<string> _open;
    private readonly Func<string, int?> _knownSize;
    private CancellationTokenSource? _running;
    private string _radius = "100";
    private string _minSystems = "100";
    private string _limit = "25";
    private bool _hideDone = true;
    private FinderSearch? _search;
    private Dictionary<string, DoneBoxel> _done = [];
    private Dictionary<string, HashSet<int>> _visited = [];
    private string _progress = "";
    private string _error = "";
    private bool _restoring;

    public BoxelFinderViewModel(Connections connections, CurrentSystemService system, ExplorationHistoryService history,
        Action<string> open, Action openAccounts, Func<string, int?>? knownSize = null)
    {
        _knownSize = knownSize ?? (_ => null);
        _connections = connections;
        _system = system;
        _history = history;
        _open = open;
        SearchCommand = new RelayCommand(() => _ = RunAsync(fresh: true));
        ContinueCommand = new RelayCommand(() => _ = RunAsync(fresh: false));
        StopCommand = new RelayCommand(() => _running?.Cancel());
        OpenAccountsCommand = new RelayCommand(openAccounts);
        system.Changed += () =>
        {
            OnPropertyChanged(nameof(HereText));
            OnPropertyChanged(nameof(CanSearch));
        };
        connections.Changed += () =>
        {
            OnPropertyChanged(nameof(SpanshOff));
            OnPropertyChanged(nameof(CanSearch));
            OnPropertyChanged(nameof(CanContinue));
        };
        history.Changed += () =>
        {
            ReadVisits();
            MarkDone();
            Refresh();
        };
        Sort = new ColumnSort<FinderBoxelRow>("boxel-finder", Refresh,
            new("Name", r => r.Name),
            new("Away", r => r.Distance),
            new("Systems", r => r.Size, DescendingFirst: true),
            new("Visited", r => r.Visited, DescendingFirst: true),
            new("Status", r => r.StatusRank));
        Restore();
        Refresh();
    }

    /// <summary>The column the list is sorted by (click a heading).</summary>
    public ColumnSort<FinderBoxelRow> Sort { get; }

    public RelayCommand SearchCommand { get; }
    public RelayCommand ContinueCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand OpenAccountsCommand { get; }

    // ---- The form ----

    public string Radius { get => _radius; set { if (Set(ref _radius, value ?? "")) Save(); } }
    public string MinSystems { get => _minSystems; set { if (Set(ref _minSystems, value ?? "")) Changed(); } }
    public string Limit { get => _limit; set { if (Set(ref _limit, value ?? "")) Changed(); } }
    public bool HideDone { get => _hideDone; set { if (Set(ref _hideDone, value)) Changed(); } }

    private void Changed()
    {
        Save();
        Refresh();
    }

    private int MinValue => ParseInt(MinSystems) is { } v ? Math.Max(0, v) : 0;
    private int LimitValue => ParseInt(Limit) is { } v ? Math.Clamp(v, 1, 200) : 25;

    private (double X, double Y, double Z)? Here => _system.Current?.Position;
    public string HereText => _system.Current is { Position: not null } s ? "From " + s.Name : "Your position is not known yet: jump to a system first.";
    public bool SpanshOff => !_connections.Config.SpanshLookups;

    // ---- Running ----

    public bool IsRunning => _running is not null;
    public bool CanSearch => !IsRunning && !SpanshOff && Here is not null;
    public bool CanContinue => !IsRunning && !SpanshOff && _search is { Finished: false };
    public string ProgressText { get => _progress; private set => Set(ref _progress, value); }
    public string Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error.Length > 0;

    public string StatusText => _search switch
    {
        null => "Nothing is asked until you press Search.",
        _ when IsRunning => "",
        { Finished: true } s => s.Note,
        { Note.Length: > 0 } s => s.Note,
        _ => "Stopped. Continue goes on where it stopped.",
    };

    private async Task RunAsync(bool fresh)
    {
        if (IsRunning || _connections.BoxelFinder.IsRunning) return;
        if (fresh)
        {
            if (Here is not { } here) return;
            if (ParseDouble(Radius) is not (> 0 and var radius))
            {
                Error = "Fill in the radius in light years.";
                return;
            }
            _search = BoxelFinder.NewSearch(here, _system.Current?.Name ?? "", Math.Min(radius, BoxelFinder.MaxRadius), DateTimeOffset.UtcNow);
            ReadVisits();
        }
        if (_search is not { } search) return;
        Error = "";
        _running = new CancellationTokenSource();
        RaiseRunning();
        try
        {
            await _connections.BoxelFinder.RunAsync(search, step =>
            {
                ProgressText = step;
                MarkDone();
                Save();
                Refresh();
            }, _running.Token);
        }
        catch (OperationCanceledException)
        {
            // Stopped: what was found stays, Continue goes on.
        }
        catch (PlotException ex)
        {
            Error = ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            Error = ex.Message;
        }
        finally
        {
            _running.Dispose();
            _running = null;
            ProgressText = "";
            MarkDone();
            Save();
            RaiseRunning();
            Refresh();
        }
    }

    private void RaiseRunning()
    {
        foreach (var n in new[] { nameof(IsRunning), nameof(CanSearch), nameof(CanContinue), nameof(StatusText) }) OnPropertyChanged(n);
    }

    // ---- What you have visited ----

    private void ReadVisits()
    {
        _visited = [];
        if (!_history.IsReady) return;
        foreach (var s in _history.Systems)
            if (BoxelName.Split(s.Name) is { } x)
            {
                if (!_visited.TryGetValue(x.Boxel.Key, out var set)) _visited[x.Boxel.Key] = set = [];
                set.Add(x.Index);
            }
    }

    private int VisitedBelow(FinderBoxel b) => _visited.TryGetValue(b.Key, out var set) ? set.Count(i => i < b.Size) : 0;

    /// <summary>A boxel you have visited every number of is remembered as completed (journals can be deleted later).</summary>
    private void MarkDone()
    {
        if (_search is null) return;
        foreach (var b in _search.Boxels.Where(b => b.Exact && b.Size > 0 && VisitedBelow(b) >= b.Size))
            if (!_done.TryGetValue(b.Key, out var d) || b.Size > d.Size)
                _done[b.Key] = new DoneBoxel(b.Size, DateTimeOffset.UtcNow);
    }

    internal BoxelStatus StatusOf(FinderBoxel b)
    {
        var visited = VisitedBelow(b);
        if (!b.Exact) return visited > 0 ? BoxelStatus.Started : BoxelStatus.New;
        if (b.Size > 0 && visited >= b.Size) return BoxelStatus.Complete;
        if (_done.TryGetValue(b.Key, out var d)) return d.Size >= b.Size ? BoxelStatus.Complete : BoxelStatus.Grown;
        return visited > 0 ? BoxelStatus.Started : BoxelStatus.New;
    }

    private bool Visible(FinderBoxel b) => b.Size >= MinValue && !(HideDone && StatusOf(b) == BoxelStatus.Complete);

    // ---- The answer ----

    public ObservableCollection<FinderBoxelRow> Rows { get; } = [];
    public bool HasRows => Rows.Count > 0;
    public bool HasSearch => _search is not null;
    public bool HasNoneShown => _search is { Boxels.Count: > 0 } && Rows.Count == 0 && !IsRunning;

    public string SearchTitle => _search is { } s
        ? $"Boxels within {s.Radius.ToString("#,0", Inv)} ly of {(s.From.Length > 0 ? s.From : "where you were")}"
        : "";

    public string SearchSummary => _search is { } s
        ? $"{Rows.Count} shown of {s.Boxels.Count} boxels · {s.CheckedCount} with their whole size known · {s.SystemsRead:#,0} systems read · searched {Format.Ago(s.Started)}"
        : "";

    /// <summary>Shows the list again, with the whole sizes the Boxel tab has looked up since.</summary>
    public void Refresh()
    {
        if (_restoring) return;
        if (_visited.Count == 0) ReadVisits();
        if (_search is { } found)
            foreach (var b in found.Boxels)
                if (_knownSize(b.Name) is { } size and > 0) BoxelFinder.Known(b, size);
        MarkDone();
        Rows.Clear();
        if (_search is { } s)
        {
            var shown = new List<FinderBoxelRow>();
            foreach (var b in s.Boxels.Where(Visible).Take(LimitValue))
            {
                var status = StatusOf(b);
                var grown = status == BoxelStatus.Grown && _done.TryGetValue(b.Key, out var d) ? b.Size - d.Size : 0;
                shown.Add(new FinderBoxelRow(b, VisitedBelow(b), status, grown, () => _open(b.Name)));
            }
            foreach (var r in Sort.Apply(shown)) Rows.Add(r);
        }
        foreach (var n in new[] { nameof(HasRows), nameof(HasSearch), nameof(HasNoneShown), nameof(SearchTitle), nameof(SearchSummary), nameof(StatusText), nameof(CanContinue) })
            OnPropertyChanged(n);
    }

    // ---- Saved ----

    public sealed record State(string Radius, string MinSystems, string Limit, bool HideDone, FinderSearch? Search,
        Dictionary<string, DoneBoxel>? Done);

    private void Save()
    {
        if (_restoring) return;
        SavedState.Save(StateFile, new State(Radius, MinSystems, Limit, HideDone, _search, _done));
    }

    private void Restore()
    {
        if (SavedState.Load<State>(StateFile) is not { } s) return;
        _restoring = true;
        _radius = s.Radius ?? "100";
        _minSystems = s.MinSystems ?? "100";
        _limit = s.Limit ?? "25";
        _hideDone = s.HideDone;
        _search = s.Search;
        _done = s.Done ?? [];
        _restoring = false;
    }

    private static int? ParseInt(string? s) =>
        int.TryParse((s ?? "").Trim().Replace(" ", "").Replace(",", ""), NumberStyles.Integer, Inv, out var v) ? v : null;

    private static double? ParseDouble(string? s) =>
        double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var v) ? v : null;
}

public enum BoxelStatus { New, Started, Complete, Grown }

/// <summary>One boxel the finder found.</summary>
public sealed class FinderBoxelRow(FinderBoxel b, int visited, BoxelStatus status, int grown, Action open)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string Name => b.Name;
    public double Distance => b.Distance;
    public int Size => b.Size;
    public int Visited => visited;
    public int StatusRank => (int)status;
    public string DistanceText => b.Distance.ToString("0.0", Inv) + " ly";
    public string SizeText => b.Exact ? b.Size.ToString("#,0", Inv) : "≥ " + b.Size.ToString("#,0", Inv);
    public string SizeTip => b.Exact
        ? "The highest number logged in the whole boxel plus one (looked up on the Boxel tab): at least this many systems exist."
        : "The highest number logged inside the radius plus one. Open the boxel for its whole size: it may hold more.";
    public string VisitedText => $"{visited.ToString("#,0", Inv)}/{b.Size.ToString("#,0", Inv)}";
    public bool IsComplete => status == BoxelStatus.Complete;
    public bool IsStarted => status == BoxelStatus.Started;
    public bool IsNew => status == BoxelStatus.New;
    public bool IsGrown => status == BoxelStatus.Grown;
    public string StatusText => status switch
    {
        BoxelStatus.Complete => "complete",
        BoxelStatus.Started => "started",
        BoxelStatus.Grown => $"{grown} new",
        _ => "not visited",
    };
    public string StatusTip => status switch
    {
        BoxelStatus.Complete => "You have visited every number from 0 to the highest logged one.",
        BoxelStatus.Started => "You have visited some of this boxel.",
        BoxelStatus.Grown => "You completed this boxel, and commanders have logged more systems in it since.",
        _ => "You have visited none of this boxel.",
    };
    public RelayCommand OpenCommand { get; } = new(open);
}
