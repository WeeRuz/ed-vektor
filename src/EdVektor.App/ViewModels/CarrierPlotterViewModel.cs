using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Navigation → Carrier plotter: Spansh's fleet carrier plotter. Jumps of up to 500 ly with the tritium each needs,
/// where to move tritium from the market to the tank, and icy rings to mine more.
/// </summary>
public sealed class CarrierPlotterViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The question and the last answer, kept between runs.</summary>
    public const string StateFile = "carrier-plotter.json";

    private readonly RouteService _routes;
    private readonly JournalService _journal;
    private readonly Connections _connections;
    private readonly Action _showRoute;
    private CancellationTokenSource? _plotting;

    private string _from = "";
    private string _to = "";
    private string _viaInput = "";
    private bool _squadron;
    private string _capacityUsed = "0";
    private bool _fuelAboard;
    private string _fuelLoaded = "1000";
    private string _tritiumStored = "0";
    private string _error = "";
    private string _progressText = "";
    private CarrierRoute? _route;
    private bool _showForm = true;
    private bool _restoring;
    private JsonObject? _stats;

    public CarrierPlotterViewModel(RouteService routes, JournalService journal, Connections connections, Action showRoute, Action openAccounts)
    {
        _routes = routes;
        _journal = journal;
        _connections = connections;
        _showRoute = showRoute;
        PlotCommand = new RelayCommand(() => _ = PlotAsync());
        Origin = new PlotOrigin(routes, connections.Plotter, () => From, () => To, () => _ = PlotAsync());
        CancelCommand = new RelayCommand(() => _plotting?.Cancel());
        UseHereCommand = new RelayCommand(() => From = _routes.SystemName ?? From);
        SwapCommand = new RelayCommand(() => (From, To) = (To, From));
        FlyCommand = new RelayCommand(Fly);
        EditCommand = new RelayCommand(() => ShowForm = true);
        OpenAccountsCommand = new RelayCommand(openAccounts);
        AddViaCommand = new RelayCommand(AddVia);
        UseCarrierCommand = new RelayCommand(UseCarrier);
        FleetCommand = new RelayCommand(() => Squadron = false);
        SquadronCommand = new RelayCommand(() => Squadron = true);
        CalculateCommand = new RelayCommand(() => FuelAboard = false);
        AboardCommand = new RelayCommand(() => FuelAboard = true);
        connections.Changed += () =>
        {
            OnPropertyChanged(nameof(SpanshOff));
            OnPropertyChanged(nameof(CanPlot));
        };
        journal.HistoryLoaded += _ => ReadStats();
        journal.LiveEntries += entries =>
        {
            if (entries.Any(e => e.Event == "CarrierStats")) ReadStats();
        };
        Restore();
        Via.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(HasVia)); Save(); };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(From) or nameof(To)) Origin.Refresh();
            if (e.PropertyName is nameof(From) or nameof(To) or nameof(Squadron) or nameof(CapacityUsed) or nameof(FuelAboard)
                or nameof(FuelLoaded) or nameof(TritiumStored) or nameof(ShowForm))
                Save();
        };
        ReadStats();
    }

    public RelayCommand PlotCommand { get; }

    /// <summary>Plotting from where you are when Spansh does not know it: from the nearest system it knows.</summary>
    public PlotOrigin Origin { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand UseHereCommand { get; }
    public RelayCommand SwapCommand { get; }
    public RelayCommand FlyCommand { get; }
    public RelayCommand EditCommand { get; }
    public RelayCommand OpenAccountsCommand { get; }
    public RelayCommand AddViaCommand { get; }
    public RelayCommand UseCarrierCommand { get; }
    public RelayCommand FleetCommand { get; }
    public RelayCommand SquadronCommand { get; }
    public RelayCommand CalculateCommand { get; }
    public RelayCommand AboardCommand { get; }

    // ---- The question ----

    public string From { get => _from; set => Set(ref _from, value ?? ""); }
    public string To { get => _to; set => Set(ref _to, value ?? ""); }
    public string HereText => _routes.SystemName is { } s ? "You are in " + s : "";

    /// <summary>Destinations on the way, in order (Spansh stops at each).</summary>
    public ObservableCollection<ViaItem> Via { get; } = [];
    public bool HasVia => Via.Count > 0;
    public string ViaInput { get => _viaInput; set => Set(ref _viaInput, value ?? ""); }

    private void AddVia()
    {
        if (string.IsNullOrWhiteSpace(ViaInput)) return;
        Via.Add(new ViaItem(ViaInput.Trim(), v => Via.Remove(v)));
        ViaInput = "";
    }

    public bool Squadron
    {
        get => _squadron;
        set
        {
            if (Set(ref _squadron, value)) OnPropertyChanged(nameof(IsFleet));
        }
    }

    public bool IsFleet => !Squadron;
    public string CapacityUsed { get => _capacityUsed; set => Set(ref _capacityUsed, value ?? ""); }

    /// <summary>Plan with the tritium aboard, rather than let Spansh work out what is needed.</summary>
    public bool FuelAboard
    {
        get => _fuelAboard;
        set
        {
            if (Set(ref _fuelAboard, value)) OnPropertyChanged(nameof(FuelCalculated));
        }
    }

    public bool FuelCalculated => !FuelAboard;
    public string FuelLoaded { get => _fuelLoaded; set => Set(ref _fuelLoaded, value ?? ""); }
    public string TritiumStored { get => _tritiumStored; set => Set(ref _tritiumStored, value ?? ""); }

    /// <summary>The last CarrierStats in the journal (opening carrier management writes it).</summary>
    public bool HasCarrier => _stats is not null;
    public string CarrierText => _stats is not { } s ? "" :
        $"{(string?)s["Name"] ?? "Your carrier"} {(string?)s["Callsign"]}".Trim() +
        (Num(s["FuelLevel"]) is { } f ? $" · {f:#,0} t tritium in the tank" : "") +
        (Used(s) is { } u ? $" · {u:#,0} t in use" : "");

    private void UseCarrier()
    {
        if (_stats is not { } s) return;
        Squadron = (string?)s["CarrierType"] is { } t && t.Contains("Squadron", StringComparison.OrdinalIgnoreCase);
        if (Used(s) is { } used) CapacityUsed = used.ToString(Inv);
        if (Num(s["FuelLevel"]) is { } fuel)
        {
            FuelLoaded = ((int)fuel).ToString(Inv);
            FuelAboard = true;
        }
    }

    /// <summary>
    /// Fills in the form from a carrier (Economy › Fleet carrier): where it is, which kind, tritium in the tank and the
    /// space in use. The destination is left as it was.
    /// </summary>
    public void UseCarrier(EdVektor.Journal.Carriers.FleetCarrier carrier)
    {
        if (carrier.System is { Length: > 0 } system) From = system;
        Squadron = carrier.Kind == EdVektor.Journal.Carriers.CarrierKind.Squadron;
        if (carrier.StatsUpdated is not null)
        {
            CapacityUsed = carrier.Space.Used.ToString(Inv);
            FuelLoaded = carrier.Fuel.ToString(Inv);
            FuelAboard = true;
        }
        ShowForm = true;
    }

    private static int? Used(JsonObject s) =>
        Num(s["SpaceUsage"]?["TotalCapacity"]) is { } total && Num(s["SpaceUsage"]?["FreeSpace"]) is { } free ? (int)(total - free) : null;

    private void ReadStats()
    {
        var entries = _journal.Entries;
        JsonObject? stats = null;
        for (var i = entries.Count - 1; i >= 0; i--)
            if (entries[i].Event == "CarrierStats")
            {
                if (JournalFiles.ReadLine(entries[i]) is { } line)
                    try { stats = JsonNode.Parse(line) as JsonObject; } catch (System.Text.Json.JsonException) { }
                break;
            }
        _stats = stats;
        OnPropertyChanged(nameof(HasCarrier));
        OnPropertyChanged(nameof(CarrierText));
    }

    /// <summary>The form; folded away after a plot so the route gets the room.</summary>
    public bool ShowForm { get => _showForm; private set { if (Set(ref _showForm, value)) OnPropertyChanged(nameof(QuestionText)); } }

    public string QuestionText =>
        $"{From}  →  {To}" + (Via.Count > 0 ? $"  ·  via {string.Join(", ", Via.Select(v => v.Name))}" : "") +
        $"  ·  {(Squadron ? "squadron carrier" : "fleet carrier")}  ·  {CapacityUsed} t in use" +
        (FuelAboard ? $"  ·  {FuelLoaded} t in the tank, {TritiumStored} t in the market" : "  ·  Spansh works out the tritium");

    public bool SpanshOff => !_connections.Config.SpanshLookups;

    // ---- Plotting ----

    public bool IsPlotting => _plotting is not null;
    public bool CanPlot => !IsPlotting && !SpanshOff;
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public string Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error.Length > 0;

    // ---- The route ----

    public ObservableCollection<CarrierJumpRow> Rows { get; } = [];
    public bool HasRoute => _route is not null;
    public string SummaryText => _route is not { } r ? "" :
        $"{r.JumpCount} carrier jumps · {NavigationViewModel.Ly(r.Distance)} · {r.TritiumUsed:#,0} t tritium" +
        (r.Restocks > 0 ? $" · restock {r.Restocks}×" : "") + $" · about {Hours(r.Duration)} at 20 min a jump";
    public string RouteTitle => _route is not { } r ? "" : $"{r.Jumps[0].Name}  →  {r.Jumps[^1].Name}";
    public string WebUrl => _route?.WebUrl ?? "";

    private static string Hours(TimeSpan t) => t.TotalHours >= 1 ? $"{t.TotalHours:0.#} h" : $"{t.TotalMinutes:0} min";

    private async Task PlotAsync()
    {
        if (IsPlotting) return;
        if (string.IsNullOrWhiteSpace(From) || string.IsNullOrWhiteSpace(To))
        {
            Error = "Fill in where the carrier starts and where it goes.";
            return;
        }
        int? fuel = null;
        var stored = 0;
        if (FuelAboard)
        {
            if (ParseInt(FuelLoaded) is not (>= 0 and <= 1000 and var f))
            {
                Error = "Tritium in the tank: 0 to 1 000 t.";
                return;
            }
            fuel = f;
            stored = Math.Max(0, ParseInt(TritiumStored) ?? 0);
        }
        var request = new CarrierRequest(From, [.. Via.Select(v => v.Name), To], Squadron, Math.Max(0, ParseInt(CapacityUsed) ?? 0), fuel, stored);

        Error = "";
        _plotting = new CancellationTokenSource();
        RaisePlotting();
        var progress = new Progress<TimeSpan>(waited => ProgressText = $"Spansh is plotting… {waited.TotalSeconds:0} s");
        ProgressText = "Sending the route to Spansh…";
        try
        {
            var (from, to) = await Origin.EndsAsync(request.From, To, t => ProgressText = t, _plotting.Token);
            request = request with { From = from, Destinations = [.. request.Destinations.SkipLast(1), to] };
            Show(await Task.Run(() => _connections.Plotter.PlotAsync(request, progress, _plotting.Token)));
        }
        catch (OperationCanceledException)
        {
            Error = "Stopped.";
        }
        catch (PlotException ex)
        {
            Error = ex.Message;
            Origin.Failed();
        }
        finally
        {
            _plotting.Dispose();
            _plotting = null;
            ProgressText = "";
            RaisePlotting();
        }
    }

    private void Show(CarrierRoute route)
    {
        _route = route;
        Rows.Clear();
        for (var i = 0; i < route.Jumps.Count; i++) Rows.Add(new CarrierJumpRow(route.Jumps[i], i));
        ShowForm = false;
        Save();
        foreach (var n in new[] { nameof(HasRoute), nameof(SummaryText), nameof(RouteTitle), nameof(WebUrl) })
            OnPropertyChanged(n);
    }

    /// <summary>Makes the carrier's jumps the current route, until "Back to game route".</summary>
    private void Fly()
    {
        if (_route is not { } r) return;
        var stops = r.Jumps.Select(j => new RouteStop(j.Name, j.Id64, null, j.Position,
            new StopHints(j.RestockAmount > 0, false, false, false, j.FuelInTank))).ToList();
        _routes.Feed(new PlannedRoute("Spansh carrier plotter", stops, DateTimeOffset.Now, false));
        _showRoute();
    }

    private void RaisePlotting()
    {
        OnPropertyChanged(nameof(IsPlotting));
        OnPropertyChanged(nameof(CanPlot));
    }

    public sealed record State(string From, string To, IReadOnlyList<string> Via, bool Squadron, string CapacityUsed, bool FuelAboard,
        string FuelLoaded, string TritiumStored, bool ShowForm, CarrierRoute? Route);

    private void Save()
    {
        if (_restoring) return;
        SavedState.Save(StateFile, new State(From, To, [.. Via.Select(v => v.Name)], Squadron, CapacityUsed, FuelAboard, FuelLoaded,
            TritiumStored, ShowForm, _route));
    }

    private void Restore()
    {
        if (SavedState.Load<State>(StateFile) is not { } s) return;
        _restoring = true;
        _from = s.From ?? "";
        _to = s.To ?? "";
        foreach (var v in s.Via ?? []) Via.Add(new ViaItem(v, i => Via.Remove(i)));
        _squadron = s.Squadron;
        _capacityUsed = s.CapacityUsed ?? "0";
        _fuelAboard = s.FuelAboard;
        _fuelLoaded = s.FuelLoaded ?? "1000";
        _tritiumStored = s.TritiumStored ?? "0";
        if (s.Route is { Jumps.Count: > 0 } route)
        {
            _route = route;
            for (var i = 0; i < route.Jumps.Count; i++) Rows.Add(new CarrierJumpRow(route.Jumps[i], i));
            _showForm = s.ShowForm;
        }
        _restoring = false;
    }

    private static int? ParseInt(string s) =>
        int.TryParse(s.Trim().Replace(" ", "").Replace(",", ""), NumberStyles.Integer, Inv, out var v) ? v : null;

    private static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
}

/// <summary>One row of a carrier route.</summary>
public sealed class CarrierJumpRow(CarrierJump jump, int index)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string NumberText => index == 0 ? "◦" : index.ToString(Inv);
    public string Name => jump.Name;
    public bool IsDestination => jump.IsDestination && index > 0;
    public bool IsRestock => jump.RestockAmount > 0;
    public string RestockText => $"RESTOCK {jump.RestockAmount.ToString("#,0", Inv)} t";
    public bool HasIcyRing => jump.HasIcyRing;
    public string RingText => jump.IsPristine ? "PRISTINE ICY RING" : "ICY RING";
    public string DistanceText => jump.Distance > 0 ? NavigationViewModel.Ly(jump.Distance) : "";
    public string FuelText => jump.FuelInTank.ToString("#,0", Inv) + " t";
    public string MarketText => jump.TritiumInMarket > 0 ? jump.TritiumInMarket.ToString("#,0", Inv) + " t" : "";
    public string UsedText => jump.FuelUsed > 0 ? jump.FuelUsed.ToString("#,0", Inv) + " t" : "";
}
