using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Controls;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Exploration › Current system: the system you are in, drawn as a strip of its bodies, the bodies as a list with
/// value and signals, and what EDSM and Spansh know about it. Each body opens on the Body page. Everything comes from the journal and updates live.
/// </summary>
public sealed class CurrentSystemViewModel : ObservableObject, ISystemStrip
{
    /// <summary>The selected body, kept between runs.</summary>
    public const string StateFile = "exploration-current.json";

    /// <summary>A planet worth at least this much once mapped is marked "worth mapping".</summary>
    public const long WorthMapping = 300_000;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly CurrentSystemService _system;
    private readonly JournalService _journal;
    private readonly Action<BodyRowViewModel>? _openBody;
    private BodyRowViewModel? _selected;
    private SelectedBody? _saved;

    /// <param name="Address">The system's address (or null when the journal did not give one).</param>
    public sealed record SelectedBody(long? Address, string System, int BodyId);

    public CurrentSystemViewModel(CurrentSystemService system, JournalService journal, Action<int>? openBody = null, Action? openAccounts = null,
        SystemViewOption? view = null)
    {
        View = view ?? new SystemViewOption();
        View.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemViewOption.HighValue)) { Rebuild(); return; }
            OnPropertyChanged(nameof(HasList));
            OnPropertyChanged(nameof(StripRowSpan));
        };
        _system = system;
        _journal = journal;
        _openBody = openBody is null ? null : row => openBody(row.Body.BodyId);
        _saved = SavedState.Load<SelectedBody>(StateFile);
        RefreshCommand = new RelayCommand(system.RefreshLookups);
        OpenAccountsCommand = new RelayCommand(() => openAccounts?.Invoke());
        system.Changed += Rebuild;
        system.LookupsChanged += RaiseDatabases;
        journal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(JournalService.State)) RaiseState();
        };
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

    /// <summary>The body list under the system view; the orrery goes without it and takes its room.</summary>
    public bool HasList => HasBodies && !View.IsOrrery;
    public int StripRowSpan => View.IsOrrery ? 2 : 1;
    public bool HasNoBodies => HasSystem && Rows.Count == 0;

    private SystemScan? Sys => _system.Current;

    public string SystemName => Sys?.Name ?? "";

    public string ArrivedText => Sys is { } s
        ? "Arrived " + s.Arrived.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv)
          + (s.HonkProgress is { } p ? $"  ·  discovery scan revealed {p * 100:0}%" : "  ·  no discovery scan yet")
        : "";

    /// <summary>The main star in words.</summary>
    public string MainStarText => Sys?.Scanned.Where(b => b.IsStar).OrderBy(b => b.DistanceLs).ThenBy(b => b.BodyId).FirstOrDefault() is { } star
        ? StarTypeText(star)
        : "";

    // ---- Bodies found ----

    public string BodiesText => Sys switch
    {
        null => "",
        { AllBodiesFound: true, BodyCount: { } n } => $"All {n} scanned",
        { BodyCount: { } n } s => $"{Math.Min(s.ScannedCount, n)} of {n} scanned",
        { } s => $"{s.ScannedCount} scanned",
    };

    public string BodiesCaption => Sys switch
    {
        null => "",
        { BodyCount: null } => "Use the discovery scanner to count the bodies",
        { AllBodiesFound: true } => "Every body found  ·  +1,000 CR each",
        { BodyCount: { } n } s when n > s.ScannedCount => $"{n - s.ScannedCount} left to find in the FSS",
        _ => "",
    };

    public double BodiesProgress => Sys is { BodyCount: > 0 and var n } s ? Math.Min(1, s.ScannedCount / (double)n!) * 100 : 0;
    public bool AllFound => Sys?.AllBodiesFound == true || Sys is { BodyCount: { } n } s && s.ScannedCount >= n;

    // ---- Value ----

    public string ValueText => Sys is { } s ? "≈ " + Format.CreditsShort(s.Value) : "";

    public string ValueCaption
    {
        get
        {
            if (Sys is not { } s) return "";
            var all = s.ValueIfMapped;
            return all > s.Value ? "≈ " + Format.CreditsShort(all) + " with every planet mapped" : "Everything worth having is in";
        }
    }

    // ---- Discoveries ----

    public string FirstText => Sys is { } s ? $"{s.Scanned.Count(b => b.FirstDiscovery)} of {s.ScannedCount}" : "";
    public bool HasFirsts => Sys?.Scanned.Any(b => b.FirstDiscovery) == true;

    public string FirstCaption
    {
        get
        {
            if (Sys is not { } s) return "";
            var mapped = s.Scanned.Count(b => b.Mapped);
            var firstMapped = s.Scanned.Count(b => b.Mapped && b.FirstMapping);
            if (mapped == 0) return HasFirsts ? "First discovered by you" : "Already discovered by others";
            return $"{mapped} mapped  ·  {firstMapped} first mapped";
        }
    }

    // ---- Signals ----

    public string SignalsText
    {
        get
        {
            if (Sys is not { } s) return "";
            var bio = s.Bodies.Values.Sum(b => b.BioSignals);
            var geo = s.Bodies.Values.Sum(b => b.GeoSignals);
            return $"{bio} bio  ·  {geo} geo";
        }
    }

    public string SignalsCaption
    {
        get
        {
            if (Sys is not { } s) return "";
            var bioBodies = s.Bodies.Values.Count(b => b.BioSignals > 0);
            var parts = new List<string>();
            if (bioBodies > 0) parts.Add(bioBodies == 1 ? "on 1 body" : $"on {bioBodies} bodies");
            var groups = s.Signals.GroupBy(x => SignalKind(x.Type)).OrderByDescending(g => g.Count())
                .Select(g => $"{g.Count()} {(g.Count() == 1 ? g.Key : Plural(g.Key))}").ToList();
            if (groups.Count > 0) parts.Add(string.Join(", ", groups));
            else if (s.NonBodyCount is > 0 and var n) parts.Add($"{n} other signals");
            return parts.Count > 0 ? string.Join("  ·  ", parts) : "No other signals";
        }
    }

    /// <summary>Bodies the discovery scan counted that are not scanned yet.</summary>
    public string UnscannedText => Sys is { BodyCount: { } n } s && n > s.ScannedCount
        ? $"+{n - s.ScannedCount} not scanned"
        : "";
    public bool HasUnscanned => UnscannedText.Length > 0;

    // ---- EDSM and Spansh ----

    public RelayCommand RefreshCommand { get; }
    public RelayCommand OpenAccountsCommand { get; }

    private EdVektor.Services.Systems.SystemLookup? Lookup => _system.Lookup;
    private RouteStop? Here => _system.Here;

    public bool LookupsOff => Lookup is not { } l || !l.EdsmOn && !l.SpanshOn;
    public bool LookupsOn => !LookupsOff;

    /// <summary>Bodies in the system as far as you know: the discovery scan's count, or what you scanned.</summary>
    private int? KnownBodies => Sys is { } s ? s.BodyCount ?? (s.ScannedCount > 0 ? s.ScannedCount : null) : null;

    private EdVektor.Services.Systems.EdsmSystem? Edsm => Here is { } h ? Lookup?.Edsm(h) : null;
    private EdVektor.Services.Systems.SpanshSystem? Spansh => Here is { SystemAddress: not null } h ? Lookup?.Spansh(h) : null;
    private bool Asking => Here is { } h && Lookup?.IsAsking(h) == true;

    public string EdsmText => Lookup is not { } l || Here is not { } h ? ""
        : !l.EdsmOn ? "Off"
        : Edsm switch
        {
            null when l.EdsmGaveUp(h) => "No answer",
            null => Asking ? "Checking…" : "Waiting",
            { Known: false } => "Not on EDSM",
            { Bodies: var n } when KnownBodies is { } total => $"{n} of {total} bodies",
            { Bodies: var n, BodyCount: { } total } => $"{n} of {total} bodies",
            { Bodies: var n } => n == 1 ? "1 body" : $"{n} bodies",
        };

    /// <summary>EDSM lacks the system or some of its bodies: your scans are worth uploading.</summary>
    public bool EdsmMissing => Edsm switch
    {
        { Known: false } => true,
        { Bodies: var n } when KnownBodies is { } total => n < total,
        { Bodies: var n, BodyCount: { } total } => n < total,
        { Bodies: 0 } => true,
        _ => false,
    };

    public bool EdsmComplete => Edsm is { Known: true } && !EdsmMissing;

    public string SpanshText => Lookup is not { } l || Here is not { } h ? ""
        : !l.SpanshOn ? "Off"
        : h.SystemAddress is null ? "No system id"
        : Spansh switch
        {
            null when l.SpanshGaveUp(h) => "No answer",
            null => Asking ? "Checking…" : "Waiting",
            { Known: false } => "Not on Spansh",
            { BodyCount: { } n } when KnownBodies is { } total => $"{n} of {total} bodies",
            { BodyCount: 1 } => "1 body",
            { BodyCount: { } n } => $"{n} bodies",
            _ => "Known, no bodies",
        };

    public bool SpanshMissing => Spansh switch
    {
        { Known: false } => true,
        { BodyCount: null or 0 } => true,
        { BodyCount: var n } when KnownBodies is { } total => n < total,
        _ => false,
    };

    public bool SpanshComplete => Spansh is { Known: true } && !SpanshMissing;

    /// <summary>Who EDSM says discovered the main star.</summary>
    public string DiscovererText => Edsm switch
    {
        { Known: false } => "Nobody on record",
        { Discoverer: { } who } when IsYou => "You (CMDR " + who + ")",
        { Discoverer: { } who } => "CMDR " + who,
        { Known: true } => "No discoverer on record",
        _ => "",
    };

    public bool IsYou => Edsm?.Discoverer is { } who && _system.Commander is { } me && string.Equals(who, me, StringComparison.OrdinalIgnoreCase);
    public bool IsOtherPlayer => Edsm?.Discoverer is not null && !IsYou;
    public bool IsNoPlayer => !IsYou && !IsOtherPlayer;

    public string DatabasesCaption
    {
        get
        {
            if (LookupsOff) return "EDSM and Spansh lookups are off in Connections.";
            var parts = new List<string>();
            if (Here is { } h && Lookup?.EdsmAsked(h) is { } t) parts.Add("Checked " + t.ToLocalTime().ToString("HH:mm", Inv));
            if (EdsmMissing || SpanshMissing) parts.Add("Missing bodies: your scans are worth uploading");
            else if (EdsmComplete && SpanshComplete) parts.Add("Both have every body");
            return string.Join("  ·  ", parts);
        }
    }

    public string? EdsmUrl => Edsm?.Url ?? (Sys is { } s ? "https://www.edsm.net/en/system/bodies/name/" + Uri.EscapeDataString(s.Name) : null);
    public string? SpanshUrl => Sys?.Address is { } id ? "https://spansh.co.uk/system/" + id.ToString(Inv) : null;

    private void RaiseDatabases()
    {
        foreach (var name in new[]
                 {
                     nameof(LookupsOff), nameof(LookupsOn), nameof(EdsmText), nameof(EdsmMissing), nameof(EdsmComplete), nameof(SpanshText),
                     nameof(SpanshMissing), nameof(SpanshComplete), nameof(DiscovererText), nameof(IsYou), nameof(IsOtherPlayer),
                     nameof(IsNoPlayer), nameof(DatabasesCaption), nameof(EdsmUrl), nameof(SpanshUrl),
                 })
            OnPropertyChanged(name);
    }

    // ---- Selection ----

    public BodyRowViewModel? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            if (_selected is not null) _selected.IsSelected = false;
            _selected = value;
            if (value is not null) value.IsSelected = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelected));
            if (value is not null && Sys is { } s && new SelectedBody(s.Address, s.Name, value.Body.BodyId) is var now && now != _saved)
            {
                _saved = now;
                SavedState.Save(StateFile, _saved);
            }
        }
    }

    public bool HasSelected => _selected is not null;

    public void Select(BodyRowViewModel row) => Selected = row;

    // ---- Building ----

    private void Rebuild()
    {
        var keep = _selected?.Body.BodyId;
        _selected = null;
        Rows.Clear();
        Strip.Clear();
        StripRows.Clear();

        if (Sys is { } sys)
        {
            foreach (var row in SystemBodies.Rows(sys, Select, _openBody)) Rows.Add(row);
            foreach (var col in SystemBodies.Columns(Rows)) Strip.Add(col);
            var (starRows, rowRings) = SystemBodies.StarRows(Rows);
            foreach (var row in starRows) StripRows.Add(row);
            RowRings = rowRings;
            Orrery = Orrery.Build(sys, Rows);

            // The body selected before (in this system), the one saved from the last run, or the main star.
            var savedHere = _saved is { } s && (s.Address is not null ? s.Address == sys.Address : s.System == sys.Name) ? s.BodyId : (int?)null;
            var want = keep ?? savedHere;
            var pick = Rows.FirstOrDefault(r => r.Body.BodyId == want) ?? Rows.FirstOrDefault();
            _selected = null;
            Selected = pick;
        }
        if (_system.Current is null) Orrery = Orrery.Empty;
        OnPropertyChanged(nameof(RowRings));
        OnPropertyChanged(nameof(Orrery));
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelected));
        RaiseState();
        RaiseDatabases();
    }

    private void RaiseState()
    {
        foreach (var name in new[]
                 {
                     nameof(IsLoading), nameof(IsNotFound), nameof(HasSystem), nameof(HasNoSystem), nameof(HasBodies), nameof(HasNoBodies), nameof(HasList),
                     nameof(SystemName), nameof(ArrivedText), nameof(MainStarText), nameof(BodiesText), nameof(BodiesCaption),
                     nameof(BodiesProgress), nameof(AllFound), nameof(ValueText), nameof(ValueCaption), nameof(FirstText),
                     nameof(HasFirsts), nameof(FirstCaption), nameof(SignalsText), nameof(SignalsCaption), nameof(UnscannedText),
                     nameof(HasUnscanned),
                 })
            OnPropertyChanged(name);
    }

    // ---- Words ----

    internal static string StarTypeText(ScannedBody b)
    {
        var name = RouteStopRow.StarName(b.StarType);
        var spectral = b.StarType is { Length: <= 2 } t && b.Subclass is { } sub && t != "N" && t != "H"
            ? $"{t}{sub} {b.Luminosity}".Trim()
            : b.Luminosity ?? "";
        if (spectral.Length == 0 || name.StartsWith("White dwarf")) return name;
        // "K2 Va" says more than "K star · K2 Va".
        return name == b.StarType + " star" ? spectral + " star" : $"{name} · {spectral}";
    }

    internal static string PlanetTypeText(string? c) => c switch
    {
        null => "",
        "Earthlike body" => "Earth-like world",
        "Water world" => "Water world",
        "Ammonia world" => "Ammonia world",
        "High metal content body" => "High metal content",
        "Metal rich body" => "Metal-rich",
        "Rocky body" => "Rocky",
        "Rocky ice body" => "Rocky ice",
        "Icy body" => "Icy",
        "Water giant" => "Water giant",
        "Helium rich gas giant" => "Helium-rich gas giant",
        "Helium gas giant" => "Helium gas giant",
        "Gas giant with water based life" => "Gas giant, water-based life",
        "Gas giant with ammonia based life" => "Gas giant, ammonia-based life",
        _ when c.StartsWith("Sudarsky class ") => "Class " + c["Sudarsky class ".Length..].Replace(" gas giant", "") + " gas giant",
        _ => c,
    };

    private static string SignalKind(string type) => type switch
    {
        "FleetCarrier" or "SquadronCarrier" => "carrier",
        "Outpost" or "Station" or "Installation" or "Megaship" or "Titan" or "AsteroidBase" or "Dock" => "station",
        _ when type.StartsWith("Station") => "station",
        "USS" => "USS",
        "NavBeacon" => "nav beacon",
        "ResourceExtraction" => "extraction site",
        "Combat" => "conflict zone",
        "Codex" => "notable phenomenon",
        _ => "other",
    };

    private static string Plural(string word) => word switch
    {
        "USS" or "other" => word,
        _ => word + "s",
    };
}

