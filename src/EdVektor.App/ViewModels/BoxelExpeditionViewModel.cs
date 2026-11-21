using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Boxels;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Scanners › Boxel › Boxel: a boxel's systems by number, a batch at a time, to fly through (the batch goes to
/// Navigation as the current route). Spansh and EDSM say what is logged; the journal says what exists (a target or a
/// plotted route to <c>… d4-40</c> proves 0–39 too); Find end helps probe the galaxy map for the real end. Several
/// boxels can be open, each with its own place; everything is saved.
/// </summary>
public sealed class BoxelExpeditionViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const string StateFile = "boxel.json";
    /// <summary>The most boxels open at once.</summary>
    public const int MaxBoxels = 24;
    /// <summary>A lookup older than this is asked again when the boxel is opened.</summary>
    public static readonly TimeSpan LookupTtl = TimeSpan.FromDays(1);

    private readonly Connections _connections;
    private readonly CurrentSystemService _system;
    private readonly RouteService _routes;
    private readonly BoxelService _proofs;
    private readonly ExplorationHistoryService _history;
    private readonly Action _showRoute;
    private readonly List<BoxelWork> _works = [];
    private BoxelWork? _work;
    private string _input = "";
    private string _error = "";
    private bool _busy;
    private bool _findEnd;
    private string _startText = "0";
    private string _batchText = "";
    private string _probeText = "";
    private bool _restoring;

    public BoxelExpeditionViewModel(Connections connections, CurrentSystemService system, RouteService routes, BoxelService proofs,
        ExplorationHistoryService history, Action showRoute, Action openAccounts)
    {
        _connections = connections;
        _system = system;
        _routes = routes;
        _proofs = proofs;
        _history = history;
        _showRoute = showRoute;

        OpenCommand = new RelayCommand(() => _ = OpenAsync(Input));
        HereCommand = new RelayCommand(() =>
        {
            if (HereBoxel is { } b) _ = OpenAsync(b.Label);
        });
        PreviousCommand = new RelayCommand(() => Move(w => w.Previous()));
        NextCommand = new RelayCommand(() => Move(w => w.Next()));
        FirstUnvisitedCommand = new RelayCommand(() => Move(w =>
        {
            if (w.Progress(Visited()).FirstUnvisited is { } i) w.Start = i;
        }));
        FlyCommand = new RelayCommand(Fly);
        RefreshCommand = new RelayCommand(() =>
        {
            if (_work is { } w) _ = LookUpAsync(w);
        });
        LoadMoreCommand = new RelayCommand(() => _ = LoadMoreAsync());
        ForgetCommand = new RelayCommand(Forget);
        ToggleFindEndCommand = new RelayCommand(() => FindEnd = !FindEnd);
        ProbeFoundCommand = new RelayCommand(() => Probe(found: true));
        ProbeMissingCommand = new RelayCommand(() => Probe(found: false));
        OpenAccountsCommand = new RelayCommand(openAccounts);

        proofs.Changed += () =>
        {
            if (GrowAll()) Save();
            Refresh();
        };
        history.Changed += Refresh;
        system.Changed += () => OnPropertyChanged(nameof(HereText));
        connections.Changed += () => OnPropertyChanged(nameof(LookupsOff));
        Restore();
        GrowAll();
        Refresh();
        // The open boxel is looked up when its last lookup is old (or there is none).
        if (_work is { } open && (open.Known is null || DateTimeOffset.UtcNow - open.Known.Asked > LookupTtl)) _ = LookUpAsync(open);
    }

    public RelayCommand OpenCommand { get; }
    public RelayCommand HereCommand { get; }
    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }
    public RelayCommand FirstUnvisitedCommand { get; }
    public RelayCommand FlyCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand LoadMoreCommand { get; }
    public RelayCommand ForgetCommand { get; }
    public RelayCommand ToggleFindEndCommand { get; }
    public RelayCommand ProbeFoundCommand { get; }
    public RelayCommand ProbeMissingCommand { get; }
    public RelayCommand OpenAccountsCommand { get; }

    // ---- Opening a boxel ----

    public string Input { get => _input; set => Set(ref _input, value ?? ""); }

    private BoxelName? HereBoxel => BoxelName.Split(_system.Current?.Name ?? _routes.SystemName)?.Boxel;
    public string HereText => HereBoxel is { } b ? "You are in " + b.Label : "The system you are in is not in a boxel (it has a proper name).";

    public ObservableCollection<BoxelChip> Chips { get; } = [];
    public bool HasChips => Chips.Count > 1;

    public string Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error.Length > 0;
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) OnPropertyChanged(nameof(CanLookUp)); } }
    public bool CanLookUp => !IsBusy;
    public bool LookupsOff => !_connections.Config.SpanshLookups && !_connections.Config.EdsmLookups;

    /// <summary>Opens a boxel by its name or a system's: one already open is switched to, a new one is added and looked up.</summary>
    public async Task OpenAsync(string text)
    {
        Error = "";
        if (Read(text) is not { } boxel)
        {
            Error = "That doesn't look like a boxel. It is a sector, four letters, a mass code and a number: Dryeia Prao DB-U d4 (or a system in it, d4-18).";
            return;
        }
        var work = _works.FirstOrDefault(w => w.Boxel == boxel);
        if (work is null)
        {
            if (_works.Count >= MaxBoxels)
            {
                Error = $"{MaxBoxels} boxels are open: forget one first.";
                return;
            }
            work = BoxelWork.New(boxel);
            work.Grow(_proofs.HighestIn(boxel));
            _works.Add(work);
        }
        Select(work);
        if (work.Known is null || DateTimeOffset.UtcNow - work.Known.Asked > LookupTtl) await LookUpAsync(work);
    }

    /// <summary>
    /// The boxel in what was written. "… d17" is boxel d17 as people write boxels, unless it is a system you have been
    /// to: then it is system 17 of boxel "… d" (the game leaves out "0-").
    /// </summary>
    private BoxelName? Read(string text)
    {
        var name = text.Trim();
        var known = _history.IsReady && _history.Systems.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
            || string.Equals(_routes.SystemName, name, StringComparison.OrdinalIgnoreCase);
        return known && BoxelName.Split(name) is { } system ? system.Boxel : BoxelName.Parse(name);
    }

    /// <summary>The whole size of an open boxel that has been looked up (null: not open, or not looked up).</summary>
    public int? SizeOf(string name) =>
        BoxelName.Parse(name) is { } b && _works.FirstOrDefault(w => w.Boxel == b) is { Known: not null, Size: > 0 } w ? w.Size : null;

    /// <summary>A boxel picked in the finder.</summary>
    public void OpenFromFinder(string name)
    {
        Input = name;
        _ = OpenAsync(name);
    }

    private void Select(BoxelWork work)
    {
        _work = work;
        _input = work.Name;
        Error = "";
        OnPropertyChanged(nameof(Input));
        FindEnd = false;
        if (work.Probe <= work.Size) work.Probe = work.NextProbe;
        Save();
        Refresh();
    }

    private async Task LookUpAsync(BoxelWork work)
    {
        if (IsBusy || work.Boxel is not { } boxel) return;
        if (LookupsOff)
        {
            Error = "Spansh and EDSM lookups are switched off in Connections.";
            return;
        }
        IsBusy = true;
        Error = "";
        try
        {
            var known = await _connections.Boxels.FetchAsync(boxel, _connections.Config.SpanshLookups, _connections.Config.EdsmLookups);
            work.LookupDone(known);
            work.Recompute(_proofs.HighestIn(boxel));
            if (work.Probe <= work.Size) work.Probe = work.NextProbe;
            Save();
        }
        catch (PlotException ex)
        {
            Error = ex.Message + " What the journal shows still counts; Refresh asks again.";
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    private async Task LoadMoreAsync()
    {
        if (IsBusy || _work is not { Known: { } known } work || work.Boxel is not { } boxel) return;
        IsBusy = true;
        Error = "";
        try
        {
            await _connections.Boxels.LoadMoreAsync(boxel, known);
            work.MoreLoaded();
            Save();
        }
        catch (PlotException ex)
        {
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    private void Forget()
    {
        if (_work is not { } w) return;
        var i = _works.IndexOf(w);
        _works.Remove(w);
        _work = _works.Count == 0 ? null : _works[Math.Clamp(i - 1, 0, _works.Count - 1)];
        _input = _work?.Name ?? "";
        OnPropertyChanged(nameof(Input));
        Save();
        Refresh();
    }

    private bool GrowAll()
    {
        var grew = false;
        foreach (var w in _works)
            if (w.Boxel is { } b) grew |= w.Grow(_proofs.HighestIn(b));
        return grew;
    }

    // ---- The open boxel ----

    public bool HasWork => _work is not null;
    public bool HasNoWork => _work is null;
    public string Title => _work?.Name ?? "";

    public string LoggedText
    {
        get
        {
            if (_work is not { } w) return "";
            if (w.Known is not { } k) return IsBusy ? "Looking up what Spansh and EDSM have logged…" : "Not looked up on Spansh or EDSM yet.";
            var reach = k.HighestLogged is { } h ? $", the highest number is {h}" : "";
            var count = $"{k.Systems.Count:#,0} systems logged on Spansh or EDSM";
            return $"{count}{reach} · asked {Format.Ago(k.Asked)}";
        }
    }

    public string ProgressText
    {
        get
        {
            if (_work is not { } w) return "";
            var visited = Visited();
            var (seen, _) = w.Progress(visited);
            var full = FullyScanned().Count(i => w.Size == 0 || i < w.Size);
            return w.Size > 0
                ? $"You have visited {seen:#,0} of {w.Size:#,0} systems and fully scanned {full:#,0}."
                : $"You have visited {seen:#,0} systems here and fully scanned {full:#,0}.";
        }
    }

    public string SizeNote => _work switch
    {
        { LastFound: { } i } w when i > (w.Known?.HighestLogged ?? -1) && i == w.Size - 1 =>
            $"The game showed that {w.Boxel?.SystemName(i)} exists (a target, a jump or a plotted route), so the boxel holds at least {w.Size:#,0} systems.",
        { Size: 0, Known.NothingLogged: true } => "Spansh and EDSM know no system in this boxel, so it may not exist. Probe number 0 with Find end.",
        _ => "",
    };
    public bool HasSizeNote => SizeNote.Length > 0;

    public string SourcesNote
    {
        get
        {
            if (_work?.Known is not { } k) return "";
            if (!k.SpanshOk) return "Spansh did not answer, so only EDSM's list is shown.";
            if (!k.EdsmOk) return "EDSM did not answer (or is off), so only Spansh's list is shown.";
            return "";
        }
    }
    public bool HasSourcesNote => SourcesNote.Length > 0;

    public bool CanLoadMore => _work?.Known?.MoreToLoad == true && !IsBusy;
    public string LoadMoreTip => _work?.Known is { } k ? $"Reads the next {BoxelLookup.PageSize} of Spansh's list ({k.SpanshRows:#,0} of {k.SpanshTotal:#,0} read)" : "";

    // The batch, as text boxes.
    public string StartText
    {
        get => _startText;
        set
        {
            if (!Set(ref _startText, value ?? "") || _restoring || _work is null) return;
            if (ParseInt(value) is { } v) Move(w => w.Start = Math.Clamp(v, 0, BoxelLookup.MaxIndex), keepText: true);
        }
    }

    public string BatchText
    {
        get => _batchText;
        set
        {
            if (!Set(ref _batchText, value ?? "") || _restoring || _work is null) return;
            if (ParseInt(value) is { } v) Move(w => w.Batch = Math.Clamp(v, 1, BoxelWork.MaxBatch), keepText: true);
        }
    }

    /// <summary>How many systems the boxel holds: the highest number Spansh or EDSM has logged plus one, raised only by the game's journal.</summary>
    public string SizeText => _work is { Size: > 0 } w ? w.Size.ToString("#,0", Inv) : "unknown";

    public string SizeTip => _work is not { } w ? "" :
        $"From the highest number Spansh or EDSM has logged ({(w.Known?.HighestLogged is { } h ? h.ToString(Inv) : "none")}) plus one. It grows only when the game shows a higher number: set it as target or plot a route to it in the galaxy map.";

    public bool SkipScanned
    {
        get => _work?.SkipScanned == true;
        set
        {
            if (_work is not { } w || w.SkipScanned == value) return;
            Move(x => x.SkipScanned = value);
        }
    }

    public bool CanPrevious => _work is { Start: > 0 };
    public bool CanNext => _work is { AtEnd: false };
    public bool CanFirstUnvisited => _work is { } w && w.Progress(Visited()).FirstUnvisited is not null;

    public string FlyText => $"Fly {Waypoints().Count:#,0} systems";
    public bool CanFly => Waypoints().Count > 0;

    public string BatchNote
    {
        get
        {
            if (_work is not { } w) return "";
            var parts = new List<string>();
            if (w.End > w.Start) parts.Add(w.Size > 0 ? $"Systems {w.Start}–{w.End - 1} of {w.Size:#,0}." : $"Systems {w.Start}–{w.End - 1}.");
            else parts.Add("Past the end of the boxel: raise the size if it holds more, or go back a batch.");
            if (w.LastSent is [var a, var b]) parts.Add($"Last sent to Navigation: {a}–{b}.");
            return string.Join(" ", parts);
        }
    }

    private void Move(Action<BoxelWork> change, bool keepText = false)
    {
        if (_work is not { } w) return;
        change(w);
        Save();
        Refresh(keepText);
    }

    /// <summary>The numbers of the batch that go on the route (the fully scanned ones left out when asked).</summary>
    private List<int> Waypoints()
    {
        if (_work is not { } w) return [];
        var skip = w.SkipScanned ? FullyScanned() : [];
        return [.. Enumerable.Range(w.Start, Math.Max(0, w.End - w.Start)).Where(i => !skip.Contains(i))];
    }

    private void Fly()
    {
        if (_work is not { Boxel: { } boxel } w) return;
        var numbers = Waypoints();
        if (numbers.Count == 0) return;
        var known = w.Known?.Systems;
        var stops = numbers.Select(i =>
        {
            var pos = known is not null && known.TryGetValue(i, out var p) && p is [var x, var y, var z] ? (x, y, z) : ((double, double, double)?)null;
            return new RouteStop(boxel.SystemName(i), null, null, pos);
        }).ToList();
        w.LastSent = [numbers[0], numbers[^1]];
        Save();
        _routes.Feed(new PlannedRoute($"Boxel {boxel.Label} · systems {numbers[0]}–{numbers[^1]}", stops, DateTimeOffset.Now, false));
        _showRoute();
    }

    // ---- Find end ----

    public bool FindEnd { get => _findEnd; set { if (Set(ref _findEnd, value)) OnPropertyChanged(nameof(FindEndText)); } }
    public string FindEndText => FindEnd ? "Hide find end" : "Find end";

    public string Prefix => _work?.Boxel?.Prefix ?? "";
    public string FirstPastEnd => _work is { Boxel: { } b } w ? b.SystemName(w.Size) : "";
    public string FirstPastEndText => _work is { } w ? $"Copy #{w.Size}" : "";

    public string ProbeText
    {
        get => _probeText;
        set
        {
            if (!Set(ref _probeText, value ?? "") || _restoring || _work is not { } w) return;
            if (ParseInt(value) is { } v)
            {
                w.Probe = Math.Clamp(v, 0, BoxelLookup.MaxIndex);
                Save();
                RaiseProbe();
            }
        }
    }

    public string ProbeName => _work is { Boxel: { } b } w ? b.SystemName(w.Probe) : "";

    public string ProbeStatus
    {
        get
        {
            if (_work is not { Boxel: { } b } w) return "";
            if (w.EndNeedsTarget)
                return $"The end is found: {b.SystemName(w.EndSystem)} is the last system. Set it as target (or plot to it) in the galaxy map, so the journal confirms it and the boxel grows to it.";
            if (w.EndFound) return $"The end is found: {b.SystemName(w.EndSystem)} is the last system.";
            var known = w.Size > 0 ? $"Proven to exist: 0–{w.Size - 1}." : "Nothing is proven to exist yet.";
            var seen = w.Seen is { } v && v >= w.Size ? $" Found in the map: {v} (target it to make it count)." : "";
            var gap = w.Missing is { } m ? $" Not in the map: {m}, so the end is below it." : "";
            return known + seen + gap;
        }
    }

    private void Probe(bool found)
    {
        if (_work is not { } w) return;
        if (found) w.ProbeFound(w.Probe);
        else w.ProbeMissing(w.Probe);
        Save();
        Refresh();
    }

    private void RaiseProbe()
    {
        foreach (var n in new[] { nameof(ProbeName), nameof(ProbeStatus) }) OnPropertyChanged(n);
    }

    // ---- The batch's systems ----

    public ObservableCollection<BoxelSystemRow> Rows { get; } = [];

    private HashSet<int> Visited() =>
        _work?.Boxel is { } b ? Mine(b).Select(x => x.Index).ToHashSet() : [];

    private HashSet<int> FullyScanned() =>
        _work?.Boxel is { } b ? Mine(b).Where(x => IsFullyScanned(x.Scan)).Select(x => x.Index).ToHashSet() : [];

    /// <summary>The systems of the boxel in the journal (jumped to), with their numbers.</summary>
    private IEnumerable<(int Index, SystemScan Scan)> Mine(BoxelName boxel)
    {
        if (!_history.IsReady) yield break;
        foreach (var s in _history.Systems)
            if (boxel.IndexOf(s.Name) is { } i) yield return (i, s);
    }

    /// <summary>Every body the honk counted has a scan.</summary>
    public static bool IsFullyScanned(SystemScan s) => s.BodyCount is > 0 and var n && s.ScannedCount >= n;

    private void Refresh() => Refresh(false);

    private void Refresh(bool keepText)
    {
        _restoring = true;
        if (!keepText && _work is { } w)
        {
            _startText = w.Start.ToString(Inv);
            _batchText = w.Batch.ToString(Inv);
        }
        if (_work is { } p) _probeText = p.Probe.ToString(Inv);
        _restoring = false;

        Chips.Clear();
        foreach (var x in _works) Chips.Add(new BoxelChip(x.Name, x == _work, () => Select(x)));

        Rows.Clear();
        if (_work is { Boxel: { } boxel } work)
        {
            var mine = Mine(boxel).GroupBy(x => x.Index).ToDictionary(g => g.Key, g => g.First().Scan);
            var known = work.Known;
            for (var i = work.Start; i < work.End; i++)
                Rows.Add(new BoxelSystemRow(i, boxel.SystemName(i), known, mine.GetValueOrDefault(i)));
        }

        foreach (var n in new[]
        {
            nameof(HasChips), nameof(HasWork), nameof(HasNoWork), nameof(Title), nameof(LoggedText), nameof(ProgressText), nameof(SizeNote),
            nameof(HasSizeNote), nameof(SourcesNote), nameof(HasSourcesNote), nameof(CanLoadMore), nameof(LoadMoreTip), nameof(StartText),
            nameof(BatchText), nameof(SizeText), nameof(SizeTip), nameof(SkipScanned), nameof(CanPrevious), nameof(CanNext), nameof(CanFirstUnvisited),
            nameof(FlyText), nameof(CanFly), nameof(BatchNote), nameof(Prefix), nameof(FirstPastEnd), nameof(FirstPastEndText),
            nameof(ProbeText), nameof(HasRows),
        })
            OnPropertyChanged(n);
        RaiseProbe();
    }

    public bool HasRows => Rows.Count > 0;

    // ---- Saved ----

    public sealed record State(List<BoxelWork> Works, string? Current);

    private void Save()
    {
        if (_restoring) return;
        SavedState.Save(StateFile, new State(_works, _work?.Name));
    }

    private void Restore()
    {
        if (SavedState.Load<State>(StateFile) is not { Works: { } works } s) return;
        foreach (var w in works.Where(w => w.Boxel is not null).Take(MaxBoxels))
        {
            w.Clamp();
            w.Recompute(_proofs.HighestIn(w.Boxel!));
            _works.Add(w);
        }
        _work = _works.FirstOrDefault(w => string.Equals(w.Name, s.Current, StringComparison.OrdinalIgnoreCase)) ?? _works.FirstOrDefault();
        _input = _work?.Name ?? "";
    }

    private static int? ParseInt(string? s) =>
        int.TryParse((s ?? "").Trim().Replace(" ", "").Replace(",", ""), NumberStyles.Integer, Inv, out var v) ? v : null;
}

/// <summary>An open boxel, to switch to.</summary>
public sealed class BoxelChip(string name, bool isCurrent, Action select)
{
    public string Name => name;
    public bool IsCurrent => isCurrent;
    public RelayCommand SelectCommand { get; } = new(select);
}

/// <summary>One system of the batch.</summary>
public sealed class BoxelSystemRow(int index, string name, BoxelKnown? known, SystemScan? visit)
{
    public string NumberText => index.ToString(CultureInfo.InvariantCulture);
    public string Name => name;

    public bool IsLogged => known?.Systems.ContainsKey(index) == true;
    public bool IsNotLogged => !IsLogged && known?.Complete == true;
    public bool IsUnknown => !IsLogged && !IsNotLogged;
    public string LoggedTip => IsLogged ? "Spansh or EDSM has this system."
        : IsNotLogged ? "Nobody has logged this system on Spansh or EDSM. It may still exist: you could be first."
        : "Not in the part of Spansh's list read so far.";

    public bool IsVisited => visit is not null;
    public string VisitedText => visit is { } v ? v.Arrived.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
    public string VisitedTip => visit is { } v
        ? $"First visit {v.Arrived.ToLocalTime():yyyy-MM-dd HH:mm}, last {v.LastVisit.ToLocalTime():yyyy-MM-dd HH:mm}."
        : "";

    public bool IsFullyScanned => visit is { } v && BoxelExpeditionViewModel.IsFullyScanned(v);
    public bool IsPartlyScanned => visit is { } v && !IsFullyScanned && v.ScannedCount > 0;
    public string ScannedText => visit switch
    {
        null => "",
        { } v when IsFullyScanned => $"✓ {v.ScannedCount}",
        { BodyCount: { } total } v => $"{v.ScannedCount}/{total}",
        { ScannedCount: > 0 } v => $"{v.ScannedCount}/?",
        _ => "",
    };
    public string ScannedTip => visit switch
    {
        null => "",
        _ when IsFullyScanned => "Every body the honk counted has a scan.",
        { BodyCount: not null } => "Bodies scanned of the number the honk counted.",
        _ => "Scans here but no honk, so the number of bodies is not known.",
    };
}
