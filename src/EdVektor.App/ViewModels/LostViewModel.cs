using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Commander › Discoveries › Lost: every time you died, where, what killed you, the rebuy, and the unsold exploration
/// and exobiology data that went with the ship (≈, worked out from the history). A death opens to show what was lost.
/// The open deaths are saved between runs.
/// </summary>
public sealed class LostViewModel : ObservableObject
{
    private const string StateFile = "discoveries-lost.json";

    private readonly DiscoveryLogService _log;
    private readonly ExplorationHistoryService _history;
    private readonly ExobiologyService _exobiology;
    private readonly Debounce _rebuild;
    private readonly HashSet<string> _open;
    private bool _built;

    public LostViewModel(DiscoveryLogService log, ExplorationHistoryService history, ExobiologyService exobiology)
    {
        _log = log;
        _history = history;
        _exobiology = exobiology;
        _open = new HashSet<string>(SavedState.Load<Saved>(StateFile)?.Open ?? [], StringComparer.Ordinal);
        _rebuild = new Debounce(TimeSpan.FromSeconds(1), Rebuild);
        Sort = new ColumnSort<DeathRow>("lost", Rebuild,
            new("Died", r => r.Death.Timestamp, DescendingFirst: true),
            new("Where", r => r.WhereText),
            new("Ship", r => r.ShipText),
            new("Cause", r => r.CauseText),
            new("Rebuy", r => r.Death.RebuyCost ?? 0, DescendingFirst: true),
            new("Carto", r => r.CartoValue, DescendingFirst: true),
            new("Exobio", r => r.BioValue, DescendingFirst: true),
            new("Lost", r => r.Total, DescendingFirst: true)).Start("Died", descending: true);
        log.Changed += OnChanged;
        history.Changed += OnChanged;
        exobiology.Changed += OnChanged;
        Rebuild();
    }

    private sealed record Saved(string[]? Open);

    public ObservableCollection<DeathRow> Deaths { get; } = [];

    /// <summary>The column the list is sorted by (click a heading); newest first until one is chosen.</summary>
    public ColumnSort<DeathRow> Sort { get; }

    public bool IsLoading => !_log.IsReady || !_history.IsReady || !_exobiology.IsReady;
    public bool HasDeaths => !IsLoading && Deaths.Count > 0;
    public bool HasNone => !IsLoading && Deaths.Count == 0;
    public string NoneText => "You have never died with the journal watching. Keep it that way: unsold data goes down with the ship.";

    public string DeathsText { get; private set; } = "";
    public string DeathsDetail { get; private set; } = "";
    public string LostText { get; private set; } = "";
    public string LostDetail { get; private set; } = "";
    public string RebuyText { get; private set; } = "";

    internal void Toggled(DeathRow row)
    {
        if (row.IsOpen) _open.Add(row.Key);
        else _open.Remove(row.Key);
        SavedState.Save(StateFile, new Saved([.. _open]));
    }

    private void OnChanged()
    {
        if (!_built || IsLoading) _rebuild.Now();
        else _rebuild.Later();
    }

    private void Rebuild()
    {
        Deaths.Clear();
        _built = !IsLoading;
        var rows = IsLoading ? [] : Build(_log.Log.Deaths, _history.Systems, _exobiology.Tracker.Analysed, this);
        foreach (var r in rows) if (_open.Contains(r.Key)) r.SetOpen(true);
        foreach (var r in Sort.Apply(rows.AsEnumerable().Reverse())) Deaths.Add(r);
        DeathsText = $"{rows.Count:#,0}";
        var last = rows.LastOrDefault();
        DeathsDetail = last is null ? "" : $"Last {last.WhenText}";
        LostText = "≈ " + Format.CreditsShort(rows.Sum(r => r.Total));
        LostDetail = $"{rows.Sum(r => r.Systems.Count):#,0} systems · {rows.Sum(r => r.Species.Count):#,0} species";
        RebuyText = Format.CreditsShort(rows.Sum(r => r.Death.RebuyCost ?? 0));
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Each death with the data lost at that moment (systems and species marked lost then).</summary>
    internal static List<DeathRow> Build(IEnumerable<Death> deaths, IEnumerable<SystemScan> systems, IEnumerable<BioRecord> analysed, LostViewModel? owner)
    {
        var systemsAt = systems.Where(s => s.LostAt is not null).ToLookup(s => s.LostAt!.Value);
        var speciesAt = analysed.Where(r => r.LostAt is not null).ToLookup(r => r.LostAt!.Value);
        return [.. deaths.Select(d => new DeathRow(d, [.. systemsAt[d.Timestamp]], [.. speciesAt[d.Timestamp]], owner))];
    }
}

/// <summary>A death; opens to show the systems and species lost.</summary>
public sealed class DeathRow : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly LostViewModel? _owner;
    private bool _isOpen;

    public DeathRow(Death death, IReadOnlyList<SystemScan> systems, IReadOnlyList<BioRecord> species, LostViewModel? owner)
    {
        Death = death;
        _owner = owner;
        Systems = [.. systems.OrderByDescending(s => s.Value).Select(s => new LostItemRow(s.Name, $"{s.ScannedCount} bodies", s.Value))];
        Species = [.. species.Select(r => new LostItemRow(r.Species, ShortBody(r), r.Payout))];
        CartoValue = Systems.Sum(s => s.Value);
        BioValue = Species.Sum(s => s.Value);
        ToggleCommand = new RelayCommand(() =>
        {
            SetOpen(!_isOpen);
            _owner?.Toggled(this);
        });
    }

    public Death Death { get; }
    public IReadOnlyList<LostItemRow> Systems { get; }
    public IReadOnlyList<LostItemRow> Species { get; }
    public long CartoValue { get; }
    public long BioValue { get; }
    public long Total => CartoValue + BioValue;
    public RelayCommand ToggleCommand { get; }

    public string Key => Death.Timestamp.UtcTicks.ToString(Inv);
    public bool IsOpen => _isOpen;
    public string ChevronText => _isOpen ? "▾" : "▸";
    public bool HasItems => Systems.Count + Species.Count > 0;
    public bool HasSystems => Systems.Count > 0;
    public bool HasSpecies => Species.Count > 0;

    public string WhenText => Death.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public string WhereText => Death.Body ?? Death.System ?? "";
    public string ShipText => Death.Ship ?? "";
    public string CauseText => Death.Killers.Count == 0 ? "No killer named" : "Killed by " + string.Join(", ", Death.Killers);
    public string CartoText => CartoValue > 0 ? Format.CreditsShort(CartoValue) : "";
    public string BioText => BioValue > 0 ? Format.CreditsShort(BioValue) : "";
    public string TotalText => Total > 0 ? Format.CreditsShort(Total) : "Nothing";
    public string RebuyText => Death.RebuyCost is { } c ? Format.CreditsShort(c) : "";

    internal void SetOpen(bool open)
    {
        if (_isOpen == open) return;
        _isOpen = open;
        OnPropertyChanged(nameof(IsOpen));
        OnPropertyChanged(nameof(ChevronText));
    }

    private static string ShortBody(BioRecord r) =>
        r.Body.StartsWith(r.System + " ", StringComparison.OrdinalIgnoreCase) ? $"{r.System} · {r.Body[(r.System.Length + 1)..]}" : r.Body;
}

/// <summary>A system or species lost.</summary>
public sealed class LostItemRow(string name, string detail, long value)
{
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    public long Value { get; } = value;
    public string ValueText => Value > 0 ? "≈ " + Format.CreditsShort(Value) : "";
}
