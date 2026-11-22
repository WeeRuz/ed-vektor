using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>Which unsold data the list shows.</summary>
public enum UnsoldKind { All, Cartographics, Exobiology }

/// <summary>The order of the unsold systems.</summary>
public enum UnsoldSort { Value, Newest, Oldest }

/// <summary>
/// Commander › Discoveries › Unsold data: everything you carry that is not sold yet, per system and body. Cartographic
/// data sells at Universal Cartographics, exobiology at Vista Genomics; both are lost if you die. Values are estimates
/// (≈): a first discovery or first footfall bonus is gone if someone else sells first. Kind, order and the open systems
/// are saved between runs.
/// </summary>
public sealed class UnsoldViewModel : ObservableObject
{
    private const string StateFile = "discoveries-unsold.json";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly ExplorationHistoryService _history;
    private readonly ExobiologyService _exobiology;
    private readonly Func<DateTimeOffset> _now;
    private readonly HashSet<string> _open;
    private UnsoldKind _kind;
    private UnsoldSort _sort;

    public UnsoldViewModel(ExplorationHistoryService history, ExobiologyService exobiology, Func<DateTimeOffset>? now = null)
    {
        _history = history;
        _exobiology = exobiology;
        _now = now ?? (() => DateTimeOffset.Now);
        var saved = SavedState.Load<Saved>(StateFile);
        _kind = saved?.Kind ?? UnsoldKind.All;
        _sort = saved?.Sort ?? UnsoldSort.Value;
        _open = new HashSet<string>(saved?.Open ?? [], StringComparer.OrdinalIgnoreCase);
        Kinds =
        [
            new(UnsoldKind.All, "All", () => Kind == UnsoldKind.All, () => Kind = UnsoldKind.All),
            new(UnsoldKind.Cartographics, "Cartographics", () => Kind == UnsoldKind.Cartographics, () => Kind = UnsoldKind.Cartographics),
            new(UnsoldKind.Exobiology, "Exobiology", () => Kind == UnsoldKind.Exobiology, () => Kind = UnsoldKind.Exobiology),
        ];
        Sorts =
        [
            new(UnsoldSort.Value, "Value", () => Sort == UnsoldSort.Value, () => Sort = UnsoldSort.Value),
            new(UnsoldSort.Newest, "Newest", () => Sort == UnsoldSort.Newest, () => Sort = UnsoldSort.Newest),
            new(UnsoldSort.Oldest, "Oldest", () => Sort == UnsoldSort.Oldest, () => Sort = UnsoldSort.Oldest),
        ];
        ExpandAllCommand = new RelayCommand(() => SetAllOpen(true));
        CollapseAllCommand = new RelayCommand(() => SetAllOpen(false));
        history.Changed += Rebuild;
        exobiology.Changed += Rebuild;
        Rebuild();
    }

    private sealed record Saved(UnsoldKind Kind, UnsoldSort Sort, string[]? Open);

    public ObservableCollection<UnsoldSystemRow> Systems { get; } = [];
    public IReadOnlyList<UnsoldChoice> Kinds { get; }
    public IReadOnlyList<UnsoldChoice> Sorts { get; }
    public RelayCommand ExpandAllCommand { get; }
    public RelayCommand CollapseAllCommand { get; }

    public UnsoldKind Kind
    {
        get => _kind;
        set
        {
            if (!Set(ref _kind, value)) return;
            Save();
            Rebuild();
        }
    }

    public UnsoldSort Sort
    {
        get => _sort;
        set
        {
            if (!Set(ref _sort, value)) return;
            Save();
            Rebuild();
        }
    }

    public bool IsLoading => !_history.IsReady || !_exobiology.IsReady;
    public bool HasSystems => !IsLoading && Systems.Count > 0;
    public bool HasNone => !IsLoading && Systems.Count == 0;
    public string NoneText => Kind switch
    {
        UnsoldKind.Cartographics => "No unsold cartographic data. Everything you have scanned is sold.",
        UnsoldKind.Exobiology => "No unsold exobiology. Every species you have analysed is sold.",
        _ => "Nothing unsold. Everything you scan and sample shows up here until you sell it.",
    };

    public string TotalText { get; private set; } = "";
    public string CartoText { get; private set; } = "";
    public string CartoDetail { get; private set; } = "";
    public string MappingText { get; private set; } = "";
    public bool HasMapping { get; private set; }
    public string ExoText { get; private set; } = "";
    public string ExoDetail { get; private set; } = "";
    public string OldestText { get; private set; } = "";
    public string OldestTip { get; private set; } = "";
    public bool IsOld { get; private set; }

    /// <summary>A system was opened or closed: remembered between runs.</summary>
    internal void Toggled(UnsoldSystemRow row)
    {
        if (row.IsOpen) _open.Add(row.Name);
        else _open.Remove(row.Name);
        Save();
    }

    private void SetAllOpen(bool open)
    {
        foreach (var r in Systems) r.SetOpen(open);
        if (open) foreach (var r in Systems) _open.Add(r.Name);
        else _open.Clear();
        Save();
    }

    private void Save() => SavedState.Save(StateFile, new Saved(_kind, _sort, [.. _open.Order(StringComparer.OrdinalIgnoreCase)]));

    private void Rebuild()
    {
        Systems.Clear();
        if (!IsLoading)
        {
            var all = Build(_history.Systems, _exobiology.Tracker.Analysed);
            Summarise(all);
            var shown = all.Select(s => s.For(Kind)).OfType<UnsoldSystemRow>();
            shown = Sort switch
            {
                UnsoldSort.Newest => shown.OrderByDescending(s => s.LastVisit),
                UnsoldSort.Oldest => shown.OrderBy(s => s.LastVisit),
                _ => shown.OrderByDescending(s => s.Total).ThenByDescending(s => s.LastVisit),
            };
            foreach (var r in shown)
            {
                r.Attach(this, _open.Contains(r.Name));
                Systems.Add(r);
            }
        }
        foreach (var c in Kinds.Concat(Sorts)) c.Refresh();
        OnPropertyChanged(string.Empty);
    }

    private void Summarise(IReadOnlyList<UnsoldSystemRow> all)
    {
        var carto = all.Where(s => s.CartoValue > 0 || s.CartoBodies > 0).ToList();
        var bio = all.SelectMany(s => s.Bodies).SelectMany(b => b.Species).ToList();
        var cartoValue = carto.Sum(s => s.CartoValue);
        var bioValue = bio.Sum(b => b.Value);
        TotalText = "≈ " + Format.CreditsShort(cartoValue + bioValue);
        CartoText = "≈ " + Format.CreditsShort(cartoValue);
        var bodies = carto.Sum(s => s.CartoBodies);
        CartoDetail = carto.Count == 0 ? "Nothing to sell"
            : $"{carto.Count:#,0} {(carto.Count == 1 ? "system" : "systems")} · {bodies:#,0} {(bodies == 1 ? "body" : "bodies")}"
              + $" · {carto.Sum(s => s.FirstCount):#,0} first discovered · {carto.Sum(s => s.FirstMappedCount):#,0} first mapped";
        var more = carto.Sum(s => s.MappingGain);
        HasMapping = more > 0;
        MappingText = $"+ ≈ {Format.CreditsShort(more)} if you map the rest of the planets";
        ExoText = "≈ " + Format.CreditsShort(bioValue);
        var foot = bio.Count(b => b.FirstFootfall);
        ExoDetail = bio.Count == 0 ? "Nothing to sell"
            : $"{bio.Count:#,0} species · {all.Count(s => s.Bodies.Any(b => b.Species.Count > 0)):#,0} {(all.Count(s => s.Bodies.Any(b => b.Species.Count > 0)) == 1 ? "system" : "systems")}"
              + (foot > 0 ? $" · {foot} with first footfall (×5)" : "");
        if (all.Count == 0)
        {
            OldestText = "";
            OldestTip = "";
            IsOld = false;
            return;
        }
        var oldest = all.MinBy(s => s.LastVisit)!;
        var days = (int)Math.Floor((_now() - oldest.LastVisit).TotalDays);
        OldestText = days < 1 ? "Oldest from today" : $"Oldest {days:#,0} {(days == 1 ? "day" : "days")} old";
        OldestTip = $"{oldest.Name}, last visited {oldest.VisitedText}.\nUnsold data is lost if you die, and a first discovery bonus is lost if someone else sells first.";
        IsOld = days >= 30;
    }

    /// <summary>Every system with something unsold, cartographic data and exobiology together.</summary>
    internal static List<UnsoldSystemRow> Build(IEnumerable<SystemScan> systems, IEnumerable<BioRecord> analysed)
    {
        var rows = new Dictionary<string, UnsoldSystemRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in systems.Where(s => s.Status == DataStatus.Unsold))
        {
            var row = new UnsoldSystemRow(s.Name, s.LastVisit);
            row.AddScan(s);
            rows[s.Name] = row;
        }
        foreach (var r in analysed.Where(r => r.Status == BioStatus.Unsold))
        {
            if (!rows.TryGetValue(r.System, out var row)) rows[r.System] = row = new UnsoldSystemRow(r.System, r.Timestamp);
            row.AddSpecies(r);
        }
        foreach (var r in rows.Values) r.Finish();
        return [.. rows.Values];
    }
}

/// <summary>A segment of the kind or order switches.</summary>
public sealed class UnsoldChoice(object value, string label, Func<bool> isActive, Action select) : ObservableObject
{
    public object Value { get; } = value;
    public string Label { get; } = label;
    public bool IsActive => isActive();
    public RelayCommand SelectCommand { get; } = new(select);
    public void Refresh() => OnPropertyChanged(nameof(IsActive));
}

/// <summary>A system with unsold data; opens to show its bodies.</summary>
public sealed class UnsoldSystemRow : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly Dictionary<string, UnsoldBodyRow> _bodies = new(StringComparer.OrdinalIgnoreCase);
    private UnsoldViewModel? _owner;
    private bool _isOpen;

    public UnsoldSystemRow(string name, DateTimeOffset lastVisit)
    {
        Name = name;
        LastVisit = lastVisit;
        ToggleCommand = new RelayCommand(() =>
        {
            SetOpen(!IsOpen);
            _owner?.Toggled(this);
        });
    }

    public string Name { get; }
    public DateTimeOffset LastVisit { get; private set; }
    public RelayCommand ToggleCommand { get; }

    /// <summary>Cartographic value, the all-bodies bonus included; 0 when only exobiology is unsold here.</summary>
    public long CartoValue { get; private set; }
    public int CartoBodies { get; private set; }
    public int FirstCount { get; private set; }
    public int FirstMappedCount { get; private set; }
    public int MappedCount { get; private set; }
    /// <summary>What mapping the planets not mapped yet would add.</summary>
    public long MappingGain { get; private set; }
    /// <summary>The bonus for finding every body (1,000 CR per body).</summary>
    public long FullScanBonus { get; private set; }
    public int? BodyCount { get; private set; }

    public long BioValue => Bodies.Sum(b => b.BioValue);
    public long Total => CartoValue + BioValue;
    public int SpeciesCount => Bodies.Sum(b => b.Species.Count);

    public IReadOnlyList<UnsoldBodyRow> Bodies { get; private set; } = [];

    public bool IsOpen => _isOpen;
    public string ChevronText => _isOpen ? "▾" : "▸";

    public string VisitedText => LastVisit.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public string BodiesText => CartoBodies == 0 ? "" : BodyCount is { } n && n > 0 ? $"{CartoBodies} / {n}" : CartoBodies.ToString(Inv);
    public bool IsComplete => BodyCount is { } n && n > 0 && CartoBodies >= n;
    public string CartoText => CartoValue > 0 ? Format.CreditsShort(CartoValue) : "";
    public string BioText => BioValue > 0 ? Format.CreditsShort(BioValue) : SpeciesCount > 0 ? "?" : "";
    public string BioTip => SpeciesCount == 0 ? "" : $"{SpeciesCount} {(SpeciesCount == 1 ? "species" : "species")} analysed, not sold";
    public string TotalText => Format.CreditsShort(Total);
    public string FirstText => FirstCount > 0 ? FirstCount.ToString(Inv) : "";
    public string MappedText => MappedCount > 0 ? MappedCount.ToString(Inv) : "";
    public string FullScanText => FullScanBonus > 0 ? $"All {BodyCount} bodies found: + {Format.CreditsShort(FullScanBonus)}" : "";
    public bool HasFullScan => FullScanBonus > 0;
    public string MappingGainText => MappingGain > 0 ? $"Mapping the rest of the planets adds ≈ {Format.CreditsShort(MappingGain)}" : "";
    public bool HasMappingGain => MappingGain > 0;

    internal void Attach(UnsoldViewModel owner, bool open)
    {
        _owner = owner;
        _isOpen = open;
    }

    internal void SetOpen(bool open)
    {
        if (_isOpen == open) return;
        _isOpen = open;
        OnPropertyChanged(nameof(IsOpen));
        OnPropertyChanged(nameof(ChevronText));
    }

    internal void AddScan(SystemScan s)
    {
        BodyCount = s.BodyCount;
        foreach (var b in s.Scanned.Where(b => b.IsStar || b.IsPlanet))
        {
            Body(b.Name).Scan = b;
            CartoBodies++;
            if (b.FirstDiscovery) FirstCount++;
            if (b.Mapped) MappedCount++;
            if (b.Mapped && b.FirstMapping) FirstMappedCount++;
            if (!b.Mapped && b.MappedValue is { } v && v > b.Value) MappingGain += v - b.Value;
        }
        FullScanBonus = s.Value - s.Scanned.Sum(b => b.Value);
        CartoValue = s.Value;
    }

    internal void AddSpecies(BioRecord r)
    {
        Body(r.Body).Species.Add(new UnsoldSpeciesRow(r));
        if (r.Timestamp > LastVisit) LastVisit = r.Timestamp;
    }

    /// <summary>Puts the bodies in the system's order (the game's body ids); bodies known only from a sample last.</summary>
    internal void Finish() =>
        Bodies = [.. _bodies.Values.OrderBy(b => b.Scan?.BodyId ?? int.MaxValue).ThenBy(b => b.FullName, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The list shows only the kind asked for; null when the system has none of it.</summary>
    internal UnsoldSystemRow? For(UnsoldKind kind) => kind switch
    {
        UnsoldKind.Cartographics => CartoBodies > 0 ? this : null,
        UnsoldKind.Exobiology => SpeciesCount > 0 ? this : null,
        _ => this,
    };

    private UnsoldBodyRow Body(string fullName)
    {
        if (!_bodies.TryGetValue(fullName, out var b)) _bodies[fullName] = b = new UnsoldBodyRow(Name, fullName);
        return b;
    }
}

/// <summary>A body with unsold data: its scan, its analysed species, or both.</summary>
public sealed class UnsoldBodyRow(string system, string fullName)
{
    public string FullName { get; } = fullName;

    /// <summary>The name without the system's ("A 2 a"); the star with the system's own name keeps it.</summary>
    public string Name { get; } = fullName.StartsWith(system + " ", StringComparison.OrdinalIgnoreCase) ? fullName[(system.Length + 1)..] : fullName;

    /// <summary>The unsold scan of the body; null when only its exobiology is unsold.</summary>
    public ScannedBody? Scan { get; internal set; }
    public List<UnsoldSpeciesRow> Species { get; } = [];

    public long CartoValue => Scan?.Value ?? 0;
    public long BioValue => Species.Sum(s => s.Value);

    public string TypeText => Scan is not { } b ? ""
        : b.IsStar ? CurrentSystemViewModel.StarTypeText(b) : CurrentSystemViewModel.PlanetTypeText(b.PlanetClass);
    public string CartoText => Scan is null ? "" : Format.CreditsShort(CartoValue);
    public bool IsFirst => Scan?.FirstDiscovery == true;
    public bool IsMapped => Scan?.Mapped == true;
    public bool IsFirstMapped => Scan is { Mapped: true } b && b.FirstMapping;
    public bool IsMappedOnly => IsMapped && !IsFirstMapped;
    public bool HasSpecies => Species.Count > 0;
    public bool IsFootfall => Species.Any(s => s.FirstFootfall);
}

/// <summary>A species analysed and not sold yet.</summary>
public sealed class UnsoldSpeciesRow(BioRecord record)
{
    public string Name { get; } = record.Species;
    public long Value { get; } = record.Payout;
    public bool FirstFootfall { get; } = record.FirstFootfall;
    public string ValueText => Value > 0 ? Format.CreditsShort(Value) : "?";
    public string Tip => FirstFootfall ? "First footfall: Vista Genomics pays five times the base value" : "";
}
