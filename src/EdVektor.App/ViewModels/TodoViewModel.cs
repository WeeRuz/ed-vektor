using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>Which column the to-do list is ordered by.</summary>
public enum TodoSort
{
    /// <summary>Shortest trip from where your ship is first (the Trip column).</summary>
    Nearest,

    /// <summary>Closest to the arrival star first.</summary>
    Distance,

    /// <summary>Most valuable first (the body's full worth).</summary>
    Value,

    /// <summary>In the system's order, as the game's system map lists the bodies.</summary>
    Body,

    /// <summary>By what is left to do: most biology signals left first, then mapping.</summary>
    Task,
}

/// <summary>
/// Exploration › To-do: what is left to do in the system you are in. Bodies the FSS has not found yet (a count), planets
/// not mapped yet and biology not sampled yet, each with what the body is worth in all and a rough trip time from your
/// ship. The page sorts by any column (click its heading, again to turn it round); the To-do overlay always lists the
/// most valuable first.
/// </summary>
public sealed class TodoViewModel : ObservableObject
{
    private const string StateFile = "exploration-todo.json";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly CurrentSystemService _system;
    private readonly Action<int> _show;
    private readonly Action<BodyRowViewModel>? _openBody;
    private readonly bool _overlay;
    private readonly TodoOption _rules;
    private TodoSort _sort;
    private bool _descending;

    /// <param name="overlay">For the To-do overlay: always the most valuable first, and the page's order is left alone.</param>
    public TodoViewModel(CurrentSystemService system, Action<int> show, Action<int>? openBody = null, bool overlay = false,
        TodoOption? rules = null)
    {
        _system = system;
        _rules = rules ?? new TodoOption();
        _show = show;
        _overlay = overlay;
        _openBody = openBody is null ? null : row => openBody(row.Body.BodyId);
        if (overlay)
        {
            _sort = TodoSort.Value;
            _descending = true;
        }
        else
        {
            var saved = SavedState.Load<Saved>(StateFile);
            _sort = saved?.Sort ?? TodoSort.Nearest;
            _descending = saved?.Descending ?? DescendingFirst(_sort);
        }
        SortNearestCommand = new RelayCommand(() => SortBy(TodoSort.Nearest));
        SortDistanceCommand = new RelayCommand(() => SortBy(TodoSort.Distance));
        SortValueCommand = new RelayCommand(() => SortBy(TodoSort.Value));
        SortBodyCommand = new RelayCommand(() => SortBy(TodoSort.Body));
        SortTaskCommand = new RelayCommand(() => SortBy(TodoSort.Task));
        system.Changed += Rebuild;
        _rules.Changed += Rebuild;
        Rebuild();
    }

    private sealed record Saved(TodoSort Sort, bool? Descending = null);

    public ObservableCollection<TodoTask> Tasks { get; } = [];

    public RelayCommand SortNearestCommand { get; }
    public RelayCommand SortDistanceCommand { get; }
    public RelayCommand SortValueCommand { get; }
    public RelayCommand SortBodyCommand { get; }
    public RelayCommand SortTaskCommand { get; }

    public TodoSort Sort => _sort;
    public bool Descending => _descending;

    /// <summary>Which way a column sorts on its first click: value and work left from the most, the rest from the least.</summary>
    private static bool DescendingFirst(TodoSort sort) => sort is TodoSort.Value or TodoSort.Task;

    /// <summary>A click on a column's heading: sort by it, or turn the order round when it is sorted by it already.</summary>
    private void SortBy(TodoSort sort)
    {
        if (_overlay) return;
        _descending = sort == _sort ? !_descending : DescendingFirst(sort);
        _sort = sort;
        SavedState.Save(StateFile, new Saved(_sort, _descending));
        Rebuild();
    }

    private string Heading(string name, TodoSort sort) => _sort != sort ? name : name + (_descending ? " ▼" : " ▲");
    public string BodyHeading => Heading("Body", TodoSort.Body);
    public string TaskHeading => Heading("To do", TodoSort.Task);
    public string DistanceHeading => Heading("Distance", TodoSort.Distance);
    public string TripHeading => Heading("Trip", TodoSort.Nearest);
    public string WorthHeading => Heading("Worth", TodoSort.Value);
    public bool IsBodySort => _sort == TodoSort.Body;
    public bool IsTaskSort => _sort == TodoSort.Task;
    public bool IsDistanceSort => _sort == TodoSort.Distance;
    public bool IsTripSort => _sort == TodoSort.Nearest;
    public bool IsWorthSort => _sort == TodoSort.Value;

    public bool IsLoading => !_system.IsReady;
    public bool HasSystem => _system.IsReady && _system.Current is not null;
    public bool HasNoSystem => _system.IsReady && _system.Current is null;
    public bool HasTasks => Tasks.Count > 0;
    public bool HasNoTasks => HasSystem && Tasks.Count == 0;

    public string SystemName { get; private set; } = "";

    /// <summary>What the FSS still has to find.</summary>
    public string FssText { get; private set; } = "";

    /// <summary>Bodies are still hidden in the FSS.</summary>
    public bool IsFssLeft { get; private set; }

    public string SummaryText { get; private set; } = "";

    public string NothingTitle { get; private set; } = "";

    // ---- For the To-do overlay ----

    /// <summary>How many tasks the overlay lists; the rest are counted in <see cref="MoreText"/>.</summary>
    public const int OverlayRows = 8;

    /// <summary>"Honk first", "3 left in FSS", "FSS done".</summary>
    public string FssShort { get; private set; } = "";

    /// <summary>The first <see cref="OverlayRows"/> tasks.</summary>
    public IReadOnlyList<TodoTask> Shown { get; private set; } = [];

    /// <summary>"+3 more" when the list is longer than the overlay shows.</summary>
    public string MoreText => Tasks.Count > OverlayRows ? $"+{Tasks.Count - OverlayRows} more" : "";
    public bool HasMore => MoreText.Length > 0;

    /// <summary>What the overlay says when there is no task.</summary>
    public string EmptyText => !_system.IsReady ? "Reading the journal…" : _system.Current is null ? "No system yet" : NothingTitle;
    public bool HasNoShown => Shown.Count == 0;

    private void Rebuild()
    {
        Tasks.Clear();
        if (_system.Current is { } sys)
        {
            SystemName = sys.Name;
            var unfound = sys.BodyCount is { } n ? Math.Max(0, n - sys.ScannedCount) : (int?)null;
            IsFssLeft = unfound > 0;
            FssText = unfound switch
            {
                null => "Not honked yet: the discovery scan tells how many bodies there are.",
                0 => "Every body found in the FSS.",
                1 => "1 body left to find in the FSS.",
                var k => $"{k} bodies left to find in the FSS.",
            };
            var here = sys.ShipBodyId is { } at && sys.Bodies.TryGetValue(at, out var ship) ? ship.DistanceLs : 0;
            var rows = SystemBodies.Rows(sys, row => _show(row.Body.BodyId), _openBody);
            var tasks = rows.Select((r, i) => TodoTask.For(r, i, here, _show, _rules.Rules)).OfType<TodoTask>().ToList();
            foreach (var t in Order(tasks, _sort, _descending)) Tasks.Add(t);
            var left = Tasks.Sum(t => t.LeftWorth);
            SummaryText = Tasks.Count == 0 ? ""
                : $"{Tasks.Count} {(Tasks.Count == 1 ? "body" : "bodies")} · about {Format.CreditsShort(left)} left to earn";
            NothingTitle = unfound == 0 ? "Nothing left to do here" : "Nothing to do yet";
            FssShort = unfound switch { null => "HONK FIRST", 0 => "FSS DONE", var k => $"{k} LEFT IN FSS" };
        }
        Shown = [.. Tasks.Take(OverlayRows)];
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The tasks in the chosen order; ties go by distance from the arrival star, then the system's order.</summary>
    internal static IEnumerable<TodoTask> Order(IEnumerable<TodoTask> tasks, TodoSort sort, bool descending)
    {
        Func<TodoTask, double> key = sort switch
        {
            TodoSort.Distance => t => t.Row.Body.DistanceLs,
            TodoSort.Value => t => t.Worth,
            TodoSort.Body => t => t.Index,
            TodoSort.Task => t => (t.BioSignals - t.BioDone) * 2 + (t.IsMap ? 1 : 0) + t.OtherSignals.Sum(s => s.Count) * 0.5,
            _ => t => t.TravelSeconds,
        };
        var ordered = descending ? tasks.OrderByDescending(key) : tasks.OrderBy(key);
        return ordered.ThenBy(t => t.Row.Body.DistanceLs).ThenBy(t => t.Index);
    }

    /// <summary>Rough supercruise time for a trip of <paramref name="ls"/> light seconds (a fit to the game's curve).</summary>
    internal static double TravelSeconds(double ls) => ls <= 1 ? 0 : 7.5 * Math.Pow(ls, 0.39);

    internal static string TravelText(double seconds)
    {
        var s = (int)Math.Round(seconds);
        return s switch
        {
            0 => "here",
            < 90 => $"~{s} s",
            < 3600 => $"~{(s + 30) / 60} min",
            _ => $"~{s / 3600} h {s % 3600 / 60:00}",
        };
    }

    internal static string Ls(double ls) => ls.ToString("#,0", Inv) + " ls";
}

/// <summary>One body with something left to do.</summary>
public sealed class TodoTask
{
    private TodoTask(BodyRowViewModel row, int index, bool map, long mapValue, int bioSignals, int bioDone, long bioValue, double travel, Action<int> show,
        IReadOnlyList<BodySignal> other)
    {
        OtherSignals = other;
        Row = row;
        Index = index;
        IsMap = map;
        MapValue = mapValue;
        BioSignals = bioSignals;
        BioDone = bioDone;
        BioValue = bioValue;
        TravelSeconds = travel;
        ShowCommand = new RelayCommand(() => show(row.Body.BodyId));
    }

    /// <summary>The task for a body, or null when nothing is left to do there.</summary>
    internal static TodoTask? For(BodyRowViewModel row, int index, double here, Action<int> show, TodoRules rules)
    {
        var b = row.Body;
        if (!rules.HasWork(b)) return null;
        var map = rules.MapLeft(b);
        var done = b.Organics.Values.Count(o => o.Stage >= 3);
        var bio = rules.BiologyLeft(b);
        var other = rules.SignalsLeft(b);
        var mapValue = map ? Math.Max(0, (b.MappedValue ?? 0) - b.Value) : 0;
        // The species analysed are paid for already: what is left is the species not sampled yet (the prediction)
        // and the ones half sampled.
        var started = b.Organics.Values.Where(o => o.Stage is > 0 and < 3).Sum(o => ExobiologyValue.Of(o.Species) ?? 0)
            * (b.WasFootfalled == false ? 5 : 1);
        var bioValue = bio ? b.BioEstimate + started : 0;
        return new TodoTask(row, index, map, mapValue, bio ? b.BioSignals : 0, done, bioValue,
            TodoViewModel.TravelSeconds(Math.Abs(b.DistanceLs - here)), show, other);
    }

    public BodyRowViewModel Row { get; }

    /// <summary>Where the body comes in the system's order.</summary>
    public int Index { get; }

    public bool IsMap { get; }
    public long MapValue { get; }
    public int BioSignals { get; }
    public int BioDone { get; }
    public long BioValue { get; }
    public double TravelSeconds { get; }
    public RelayCommand ShowCommand { get; }

    public bool HasBio => BioSignals > 0;

    /// <summary>The other signals on the body still to go and see (Settings › To-do): geology, human, Guardian…</summary>
    public IReadOnlyList<BodySignal> OtherSignals { get; }
    public bool HasOther => OtherSignals.Count > 0;

    /// <summary>"GEO 2 · GUARDIAN 1".</summary>
    public string OtherText => string.Join(" · ", OtherSignals.Select(s => $"{Short(s.Type)} {s.Count}"));

    private static string Short(string type) => type switch
    {
        "Geological" => "GEO",
        _ => type.ToUpperInvariant(),
    };
    public string BioText => $"BIO {BioDone}/{BioSignals}";
    /// <summary>
    /// What the body is worth in all once mapped and sampled (the same worth as high value bodies, the list and the
    /// alerts): scan, mapping, species sampled and the prediction for those not sampled yet.
    /// </summary>
    public long Worth => Row.Body.TotalValue;

    /// <summary>What is still to earn there: mapping, and the species not sampled yet.</summary>
    public long LeftWorth => MapValue + BioValue;

    public string DistanceText => TodoViewModel.Ls(Row.Body.DistanceLs);
    public string TravelText => TodoViewModel.TravelText(TravelSeconds);

    public string WorthText => Format.CreditsShort(Worth);

    public string WorthTip
    {
        get
        {
            var lines = new List<string> { $"Worth in all: ≈ {Format.Credits(Worth)}", $"Still to earn: ≈ {Format.Credits(LeftWorth)}" };
            if (IsMap) lines.Add($"   Mapping adds {Format.Credits(MapValue)}");
            if (HasBio)
                lines.Add(BioValue > 0
                    ? $"   Species left ≈ {Format.Credits(BioValue)}"
                    : "   Species left: not valued (no prediction for this planet)");
            return string.Join("\n", lines);
        }
    }
}
