using System.Collections.ObjectModel;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// The Body page: one body of the system you are in, drawn large, with everything the journal says about it. The strip
/// on top picks the body; Exploration opens a body here. Updates live.
/// </summary>
public sealed class BodyViewModel : ObservableObject, ISystemStrip
{
    /// <summary>The body shown, kept between runs.</summary>
    public const string StateFile = "body-selected.json";

    private readonly CurrentSystemService _system;
    private readonly JournalService _journal;
    private BodyRowViewModel? _selected;
    private CurrentSystemViewModel.SelectedBody? _saved;

    /// <summary>The body the game pointed at last (system and body id); null before the first look.</summary>
    private (long? System, int? Body)? _followed;

    public BodyViewModel(CurrentSystemService system, JournalService journal, SystemViewOption? view = null)
    {
        View = view ?? new SystemViewOption();
        _system = system;
        _journal = journal;
        _saved = SavedState.Load<CurrentSystemViewModel.SelectedBody>(StateFile);
        system.Changed += Rebuild;
        View.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemViewOption.HighValue)) Rebuild();
        };
        journal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(JournalService.State)) RaiseState();
        };
        journal.TargetChanged += () => Follow();
        Rebuild();
    }

    public ObservableCollection<BodyRowViewModel> Rows { get; } = [];
    public ObservableCollection<StripColumn> Strip { get; } = [];
    public ObservableCollection<StripRow> StripRows { get; } = [];
    public IReadOnlyList<RowRing> RowRings { get; private set; } = [];
    public Orrery Orrery { get; private set; } = Orrery.Empty;
    public SystemViewOption View { get; }

    public bool IsLoading => !_system.IsReady && _journal.State != JournalState.NotFound;
    public bool IsNotFound => _journal.State == JournalState.NotFound;
    public bool HasSystem => _system.IsReady && _system.Current is not null;
    public bool HasNoSystem => _system.IsReady && _system.Current is null && !IsNotFound;
    public bool HasBodies => Rows.Count > 0;
    public bool HasNoBodies => HasSystem && Rows.Count == 0;

    public string SystemName => _system.Current?.Name ?? "";

    public string UnscannedText => _system.Current is { BodyCount: { } n } s && n > s.ScannedCount ? $"+{n - s.ScannedCount} not scanned" : "";
    public bool HasUnscanned => UnscannedText.Length > 0;

    public BodyRowViewModel? Selected
    {
        get => _selected;
        private set
        {
            if (_selected == value) return;
            if (_selected is not null) _selected.IsSelected = false;
            _selected = value;
            if (value is not null) value.IsSelected = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelected));
            if (value is not null && _system.Current is { } s && new CurrentSystemViewModel.SelectedBody(s.Address, s.Name, value.Body.BodyId) is var now && now != _saved)
            {
                _saved = now;
                SavedState.Save(StateFile, _saved);
            }
        }
    }

    public bool HasSelected => _selected is not null;

    /// <summary>Shows the body with this id (from Exploration).</summary>
    public void Show(int bodyId)
    {
        if (Rows.FirstOrDefault(r => r.Body.BodyId == bodyId) is { } row) Selected = row;
    }

    private void Select(BodyRowViewModel row) => Selected = row;

    /// <summary>
    /// Follows the game: when it points at another body, that body is shown. The game says which body you are at
    /// (ApproachBody and the like) only once you are close, but you can start mapping from further out, so the target
    /// you fly to (Status.json) counts first, then the body Status.json says you are near, then where the journal put
    /// the ship. A body you pick yourself stays until the game points somewhere new. The first look only notes where
    /// the game points, so the body you had open last time comes back on start.
    /// </summary>
    private void Follow(bool firstLook = false)
    {
        if (_system.Current is not { } sys) return;
        var at = (sys.Address, GameBody(sys, _journal.Target));
        if (at == _followed) return;
        if (firstLook)
        {
            _followed = at;
            return;
        }
        if (at.Item2 is not { } id || Rows.FirstOrDefault(r => r.Body.BodyId == id) is not { } row) return;
        _followed = at;
        Selected = row;
    }

    /// <summary>The body in <paramref name="sys"/> the game points at, or null.</summary>
    internal static int? GameBody(SystemScan sys, GameTarget target)
    {
        if (target.TargetBodyId is { } id && (target.TargetSystem is null || target.TargetSystem == sys.Address) && sys.Bodies.ContainsKey(id))
            return id;
        if (target.NearBody is { } near
            && sys.Bodies.Values.FirstOrDefault(b => string.Equals(b.Name, near, StringComparison.OrdinalIgnoreCase)) is { } here)
            return here.BodyId;
        return sys.ShipBodyId;
    }

    private void Rebuild()
    {
        var keep = _selected?.Body.BodyId;
        _selected = null;
        Rows.Clear();
        Strip.Clear();
        StripRows.Clear();
        if (_system.Current is { } sys)
        {
            foreach (var row in SystemBodies.Rows(sys, Select)) Rows.Add(row);
            foreach (var col in SystemBodies.Columns(Rows)) Strip.Add(col);
            var (starRows, rowRings) = SystemBodies.StarRows(Rows);
            foreach (var row in starRows) StripRows.Add(row);
            RowRings = rowRings;
            Orrery = Orrery.Build(sys, Rows);
            var savedHere = _saved is { } s && (s.Address is not null ? s.Address == sys.Address : s.System == sys.Name) ? s.BodyId : (int?)null;
            var want = keep ?? savedHere;
            Selected = Rows.FirstOrDefault(r => r.Body.BodyId == want) ?? Rows.FirstOrDefault();
            Follow(firstLook: _followed is null);
        }
        if (_system.Current is null) Orrery = Orrery.Empty;
        OnPropertyChanged(nameof(RowRings));
        OnPropertyChanged(nameof(Orrery));
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelected));
        RaiseState();
    }

    private void RaiseState()
    {
        foreach (var name in new[]
                 {
                     nameof(IsLoading), nameof(IsNotFound), nameof(HasSystem), nameof(HasNoSystem), nameof(HasBodies), nameof(HasNoBodies),
                     nameof(SystemName), nameof(UnscannedText), nameof(HasUnscanned),
                 })
            OnPropertyChanged(name);
    }
}
