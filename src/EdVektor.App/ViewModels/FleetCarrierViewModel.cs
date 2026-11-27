using System.Globalization;
using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Journal.Carriers;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Economy › Fleet carrier: your carrier (and your squadron's) from the journal. Tabs: Carrier (where it is, the jump
/// countdown and cooldown, tritium, bank, capacity, services), Orders (its market orders), Jumps (where it has been,
/// and a rough time for a route) and Log (everything you did with it).
/// </summary>
public sealed class FleetCarrierViewModel : ObservableObject, IPageTabs
{
    public const string CarrierTab = "carrier";
    public const string OrdersTab = "orders";
    public const string JumpsTab = "jumps";
    public const string LogTab = "log";
    private const string StateFile = "fleet-carrier.json";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly FleetCarrierService _service;
    private readonly SettingsStore? _settings;
    private readonly Action<FleetCarrier>? _planRoute;
    private PageTabViewModel _tab;
    private CarrierKind _kind;
    private string _estimateJumps = "10";
    private FleetCarrier? _carrier;

    private sealed record Saved(CarrierKind Kind, string? EstimateJumps);

    public FleetCarrierViewModel(FleetCarrierService service, SettingsStore? settings = null, Action<FleetCarrier>? planRoute = null)
    {
        _service = service;
        _settings = settings;
        _planRoute = planRoute;
        Tabs =
        [
            new(CarrierTab, "Carrier", "Where your carrier is, its jump countdown and cooldown, tritium, bank, capacity and services.", Select),
            new(OrdersTab, "Orders", "The buy and sell orders on your carrier's market.", Select),
            new(JumpsTab, "Jumps", "Where your carrier has been, and about how long a route of jumps takes.", Select),
            new(LogTab, "Log", "Everything you did with your carrier: jumps, money, tritium, services and orders.", Select),
        ];
        var savedTab = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Carrier));
        _tab = Tabs.FirstOrDefault(t => t.Key == savedTab) ?? Tabs[0];
        _tab.IsSelected = true;
        if (SavedState.Load<Saved>(StateFile) is { } saved)
        {
            _kind = saved.Kind;
            _estimateJumps = saved.EstimateJumps ?? _estimateJumps;
        }

        ShowPersonalCommand = new RelayCommand(() => Show(CarrierKind.Personal));
        ShowSquadronCommand = new RelayCommand(() => Show(CarrierKind.Squadron));
        PlanRouteCommand = new RelayCommand(() => { if (_carrier is { } c) _planRoute?.Invoke(c); });

        service.Changed += Refresh;
        service.Ticked += RefreshTimer;
        Refresh();
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public bool IsCarrierTab => _tab.Key == CarrierTab;
    public bool IsOrdersTab => _tab.Key == OrdersTab;
    public bool IsJumpsTab => _tab.Key == JumpsTab;
    public bool IsLogTab => _tab.Key == LogTab;

    public RelayCommand ShowPersonalCommand { get; }
    public RelayCommand ShowSquadronCommand { get; }
    public RelayCommand PlanRouteCommand { get; }

    public bool IsLoading => !_service.IsReady;
    public bool HasCarrier => _service.IsReady && _carrier is not null;
    public bool HasNoCarrier => _service.IsReady && _carrier is null;

    /// <summary>Your own carrier was scrapped: when, and what it paid back.</summary>
    public string ScrappedText { get; private set; } = "";
    public bool HasScrapped => ScrappedText.Length > 0;

    // ---- Which carrier ----

    /// <summary>You have both your own carrier and a squadron carrier: a switch picks one.</summary>
    public bool HasChoice { get; private set; }
    public bool IsPersonal => _kind == CarrierKind.Personal;
    public bool IsSquadron => _kind == CarrierKind.Squadron;
    public string PersonalTitle { get; private set; } = "";
    public string SquadronTitle { get; private set; } = "";

    // ---- Identity ----

    public string KindText { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Callsign { get; private set; } = "";
    public bool HasCallsign => Callsign.Length > 0;
    public string SystemName { get; private set; } = "";
    public bool HasSystem => SystemName.Length > 0;
    public string BodyText { get; private set; } = "";
    public bool HasBody => BodyText.Length > 0;
    public string DockingText { get; private set; } = "";
    public bool AllowNotorious { get; private set; }
    public bool IsDecommissioning { get; private set; }
    public string DecommissionText { get; private set; } = "";
    public string StatsText { get; private set; } = "";

    /// <summary>Carrier management has been opened at least once (tritium, bank, capacity and services are known).</summary>
    public bool HasStats { get; private set; }
    public bool HasNoStats => HasCarrier && !HasStats;

    // ---- Jump ----

    public string PhaseText { get; private set; } = "";
    public bool IsReadyPhase { get; private set; }
    public bool IsCountdown { get; private set; }
    public bool IsLockdown { get; private set; }
    public bool IsCooldown { get; private set; }
    public bool HasTimer => !IsReadyPhase;

    /// <summary>The time left is big; "No jump scheduled" is smaller.</summary>
    public double TimerFontSize => HasTimer ? 30 : 20;

    /// <summary>"To" before a countdown's destination, "At" before where it cools down.</summary>
    public string TimerPrefix => IsCooldown ? "At" : "To";
    public string TimerText { get; private set; } = "";
    public string TimerSystem { get; private set; } = "";
    public bool HasTimerSystem => TimerSystem.Length > 0;
    public string TimerBody { get; private set; } = "";
    public bool HasTimerBody => TimerBody.Length > 0;
    public string TimerDetail { get; private set; } = "";
    public string TimerNote { get; private set; } = "";
    public bool HasTimerNote => TimerNote.Length > 0;
    public double TimerProgress { get; private set; }

    public string TimingSources =>
        "The departure time comes from the game's journal (CarrierJumpRequest) and already includes any wait for busy servers.\n\n" +
        "The 5-minute cooldown after a jump is from Frontier's notes when carriers launched (update 1.43, June 2020); the journal does not record it.\n\n" +
        "The lockdown (about 3 min 20 s before departure) and the cancel cutoff (10 minutes before) come from the community wiki, not Frontier.";

    // ---- Tritium ----

    public string FuelText { get; private set; } = "";
    public double FuelFraction { get; private set; }
    public bool ShowTank { get; private set; }
    public string JumpRangeText { get; private set; } = "";

    // ---- Bank ----

    public string BalanceText { get; private set; } = "";
    public string AvailableText { get; private set; } = "";
    public string ReserveText { get; private set; } = "";
    public IReadOnlyList<CarrierFact> Tariffs { get; private set; } = [];
    public bool HasTariffs => Tariffs.Count > 0;

    // ---- Capacity ----

    public string CapacityText { get; private set; } = "";
    public CapacityRow Cargo { get; private set; } = CapacityRow.Empty;
    public CapacityRow Reserved { get; private set; } = CapacityRow.Empty;
    public CapacityRow Crew { get; private set; } = CapacityRow.Empty;
    public CapacityRow ShipPacks { get; private set; } = CapacityRow.Empty;
    public CapacityRow ModulePacks { get; private set; } = CapacityRow.Empty;
    public CapacityRow Free { get; private set; } = CapacityRow.Empty;

    // ---- Services ----

    public IReadOnlyList<CarrierServiceRow> Services { get; private set; } = [];
    public bool HasServices => Services.Count > 0;
    public string ServicesText { get; private set; } = "";
    public string PacksText { get; private set; } = "";
    public bool HasPacks => PacksText.Length > 0;

    // ---- Orders ----

    public IReadOnlyList<OrderRow> Orders { get; private set; } = [];
    public bool HasOrders => Orders.Count > 0;
    public bool HasNoOrders => HasCarrier && Orders.Count == 0;
    public string OrdersText { get; private set; } = "";

    // ---- Jumps ----

    public IReadOnlyList<JumpRow> Jumps { get; private set; } = [];
    public bool HasJumps => Jumps.Count > 0;
    public bool HasNoJumps => HasCarrier && Jumps.Count == 0;
    public string JumpsText { get; private set; } = "";

    /// <summary>How many jumps the route estimate is for (typed by you, kept between runs).</summary>
    public string EstimateJumps
    {
        get => _estimateJumps;
        set
        {
            if (!Set(ref _estimateJumps, value ?? "")) return;
            Save();
            OnPropertyChanged(nameof(EstimateText));
        }
    }

    public string EstimateText
    {
        get
        {
            if (_carrier is null) return "";
            if (!int.TryParse(EstimateJumps.Trim(), NumberStyles.Integer, Inv, out var n) || n <= 0 || n > 1000) return "Type a number of jumps.";
            var t = _carrier.RouteEstimate(DateTimeOffset.UtcNow, n);
            return $"At least {Long(t)} for {n} {(n == 1 ? "jump" : "jumps")}, arriving about {DateTimeOffset.Now.Add(t):ddd HH:mm}";
        }
    }

    // ---- Log ----

    public IReadOnlyList<LogRow> Log { get; private set; } = [];
    public bool HasLog => Log.Count > 0;
    public bool HasNoLog => HasCarrier && Log.Count == 0;
    public string LogText { get; private set; } = "";

    /// <summary>A note under lists for a squadron carrier: other members' doings are not in your journal.</summary>
    public string SquadronNote => _carrier?.Kind == CarrierKind.Squadron
        ? "Only what you did is in your journal; other squadron members' jumps and orders show when the game next reports them."
        : "";
    public bool HasSquadronNote => SquadronNote.Length > 0;

    // ---- Building ----

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsCarrierTab));
        OnPropertyChanged(nameof(IsOrdersTab));
        OnPropertyChanged(nameof(IsJumpsTab));
        OnPropertyChanged(nameof(IsLogTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Carrier)] = tab.Key;
        _settings.Save();
    }

    private void Show(CarrierKind kind)
    {
        if (_kind == kind) return;
        _kind = kind;
        Save();
        Refresh();
    }

    private void Save() => SavedState.Save(StateFile, new Saved(_kind, _estimateJumps));

    private void Refresh()
    {
        var now = DateTimeOffset.UtcNow;
        var t = _service.Tracker;
        var active = t.Active(now);
        _carrier = active.FirstOrDefault(c => c.Kind == _kind) ?? active.FirstOrDefault();
        HasChoice = active.Count > 1;
        PersonalTitle = t.Personal?.Title ?? "";
        SquadronTitle = t.Squadron?.Title ?? "";

        ScrappedText = t.Personal is { } own && own.IsDecommissioned(now) && own.Decommission is { } d
            ? $"Your fleet carrier {own.Title}{(own.Callsign.Length > 0 && own.Callsign != own.Title ? $" ({own.Callsign})" : "")} was decommissioned on " +
              $"{d.ScrapTime.ToLocalTime():d MMM yyyy}, with a refund of {Format.CreditsShort(d.Refund)}."
            : "";

        if (_carrier is { } c) Fill(c, now);
        else
        {
            Orders = [];
            Jumps = [];
            Log = [];
            Services = [];
            Tariffs = [];
        }
        RefreshTimer();
        OnPropertyChanged(string.Empty);
    }

    private void Fill(FleetCarrier c, DateTimeOffset now)
    {
        var squadron = c.Kind == CarrierKind.Squadron;
        KindText = squadron ? "SQUADRON CARRIER" : "FLEET CARRIER";
        Title = c.Title;
        Callsign = c.Callsign != c.Title ? c.Callsign : "";
        SystemName = c.System ?? "";
        BodyText = c.Body ?? "";
        DockingText = "Docking: " + CarrierNames.Docking(c.DockingAccess);
        AllowNotorious = c.AllowNotorious;
        IsDecommissioning = c.PendingDecommission || c.Decommission is not null;
        DecommissionText = c.Decommission is { } d
            ? $"Scrapped on {d.ScrapTime.ToLocalTime():d MMM yyyy HH:mm} unless the decommission is cancelled first · refund {Format.CreditsShort(d.Refund)}"
            : c.PendingDecommission ? "Carrier management reports a decommission, but the journal did not say when it completes." : "";
        HasStats = c.StatsUpdated is not null;
        StatsText = c.StatsUpdated is { } s
            ? $"From carrier management, {Format.Ago(s, now)}." + (squadron ? " Changes other members make show the next time you open it." : "")
            : "";

        FuelText = $"{c.Fuel:#,0} t";
        ShowTank = !squadron;
        FuelFraction = Math.Clamp(c.Fuel / (double)CarrierTiming.TankSize, 0, 1);
        JumpRangeText = c.JumpRangeMax > 0 ? $"Jump range {c.JumpRange:0} / {c.JumpRangeMax:0} ly" : "";

        var b = c.Bank;
        BalanceText = Format.CreditsShort(b.Balance);
        AvailableText = Format.Credits(b.Available);
        ReserveText = Format.Credits(b.Reserve) + (b.ReservePercent is { } rp ? $" ({rp}%)" : "");
        Tariffs = [.. b.Tariffs.OrderBy(kv => kv.Key == "general" ? 0 : 1).ThenBy(kv => CarrierNames.Tariff(kv.Key))
            .Select(kv => new CarrierFact(CarrierNames.Tariff(kv.Key), kv.Value + "%"))];

        var sp = c.Space;
        CapacityText = sp.Total > 0 ? $"{sp.Used:#,0} of {sp.Total:#,0} t in use" : "";
        Cargo = CapacityRow.Of(sp.Cargo, sp.Total);
        Reserved = CapacityRow.Of(sp.CargoReserved, sp.Total);
        Crew = CapacityRow.Of(sp.Crew, sp.Total);
        ShipPacks = CapacityRow.Of(sp.ShipPacks, sp.Total);
        ModulePacks = CapacityRow.Of(sp.ModulePacks, sp.Total);
        Free = CapacityRow.Of(sp.Free, sp.Total);

        Services = [.. c.Services
            .OrderBy(x => x.Activated ? x.Suspended ? 1 : 0 : 2)
            .ThenBy(x => x.Role == "Captain" ? 0 : 1)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => new CarrierServiceRow(x))];
        var on = c.Services.Count(x => x.Activated && !x.Suspended);
        ServicesText = c.Services.Count == 0 ? "" : $"{on} of {c.Services.Count} running";
        PacksText = c.Packs.Count == 0 ? "" :
            string.Join(" · ", c.Packs.Select(p => $"{(p.IsShipPack ? "Shipyard" : "Outfitting")}: {CarrierNames.Split(p.Theme)} (tier {p.Tier})"));

        Orders = [.. c.Orders.Select(o => new OrderRow(o))];
        var buying = c.Orders.Count(o => o.Buying is not null);
        var selling = c.Orders.Count(o => o.Selling is not null);
        OrdersText = Orders.Count == 0 ? "" : $"Buying {buying} · selling {selling}";

        Jumps = [.. c.Jumps.Reverse().Select(j => new JumpRow(j))];
        var systems = c.Jumps.Select(j => j.System).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        JumpsText = c.Jumps.Count == 0 ? "" :
            $"{c.Jumps.Count} {(c.Jumps.Count == 1 ? "jump" : "jumps")} · {systems} {(systems == 1 ? "system" : "systems")} · since {c.Jumps[0].Time.ToLocalTime():d MMM yyyy}";

        Log = [.. c.Log.Reverse().Take(1000).Select(l => new LogRow(l))];
        LogText = c.Log.Count == 0 ? "" : $"{c.Log.Count} {(c.Log.Count == 1 ? "entry" : "entries")}";
    }

    /// <summary>The jump card, every second while a countdown or cooldown runs.</summary>
    private void RefreshTimer()
    {
        var now = DateTimeOffset.UtcNow;
        var timer = _carrier?.Timer(now);
        var squadron = _carrier?.Kind == CarrierKind.Squadron;
        IsReadyPhase = timer is null;
        IsCountdown = timer?.Phase == CarrierPhase.Countdown;
        IsLockdown = timer?.Phase == CarrierPhase.Lockdown;
        IsCooldown = timer?.Phase == CarrierPhase.Cooldown;
        TimerNote = "";
        switch (timer)
        {
            case null:
                PhaseText = "READY";
                TimerText = squadron ? "No jump you scheduled" : "No jump scheduled";
                TimerSystem = "";
                TimerBody = "";
                TimerDetail = squadron
                    ? "The journal has only the jumps you schedule, not other members'. The carrier's place updates when the game next reports it."
                    : "Schedule a jump in carrier management: the countdown, and the cooldown after the jump, show here.";
                TimerProgress = 0;
                break;
            case { Phase: CarrierPhase.Countdown or CarrierPhase.Lockdown }:
            {
                var left = timer.Left(now);
                PhaseText = IsLockdown ? "LOCKDOWN" : "JUMP COUNTDOWN";
                TimerText = left is { } lt ? Clock(lt) : "Scheduled";
                TimerSystem = timer.System;
                TimerBody = timer.Body ?? "";
                TimerDetail = (timer.Ends, left) switch
                {
                    ({ } dep, { } l) when l > CarrierTiming.CancelCutoff =>
                        $"Departs {Local(dep)} · can be cancelled until about {Local(dep - CarrierTiming.CancelCutoff)}",
                    ({ } dep, { } l) when l > CarrierTiming.Lockdown =>
                        $"Departs {Local(dep)} · too late to cancel · lockdown from about {Local(dep - CarrierTiming.Lockdown)}",
                    ({ } dep, _) => $"Departs {Local(dep)} · pads closed, services stopped",
                    _ => "The journal did not give a departure time.",
                };
                TimerNote = squadron ? "You scheduled this jump: it is in your journal." : "";
                TimerProgress = timer.Progress(now);
                break;
            }
            default:
            {
                var left = timer.Left(now) ?? TimeSpan.Zero;
                PhaseText = "COOLDOWN";
                TimerText = (timer.Estimated ? "≈ " : "") + Clock(left);
                TimerSystem = timer.System;
                TimerBody = timer.Body ?? "";
                TimerDetail = $"Arrived · can jump again from about {Local(timer.Ends!.Value)}";
                TimerNote = timer.Estimated
                    ? "Counted from the departure: the journal records the arrival only when you are aboard, so the cooldown ends a little later."
                    : "";
                TimerProgress = timer.Progress(now);
                break;
            }
        }
        OnPropertyChanged(nameof(PhaseText));
        OnPropertyChanged(nameof(IsReadyPhase));
        OnPropertyChanged(nameof(IsCountdown));
        OnPropertyChanged(nameof(IsLockdown));
        OnPropertyChanged(nameof(IsCooldown));
        OnPropertyChanged(nameof(HasTimer));
        OnPropertyChanged(nameof(TimerFontSize));
        OnPropertyChanged(nameof(TimerPrefix));
        OnPropertyChanged(nameof(TimerText));
        OnPropertyChanged(nameof(TimerSystem));
        OnPropertyChanged(nameof(HasTimerSystem));
        OnPropertyChanged(nameof(TimerBody));
        OnPropertyChanged(nameof(HasTimerBody));
        OnPropertyChanged(nameof(TimerDetail));
        OnPropertyChanged(nameof(TimerNote));
        OnPropertyChanged(nameof(HasTimerNote));
        OnPropertyChanged(nameof(TimerProgress));
        OnPropertyChanged(nameof(EstimateText));
    }

    private static string Local(DateTimeOffset t) => t.ToLocalTime().ToString("HH:mm:ss", Inv);

    /// <summary>"14:05" (minutes and seconds) or "1:02:03".</summary>
    internal static string Clock(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";

    /// <summary>"2 h 40 min", "35 min".</summary>
    internal static string Long(TimeSpan t)
    {
        var minutes = (int)Math.Ceiling(t.TotalMinutes);
        if (minutes < 60) return $"{minutes} min";
        var days = minutes / (24 * 60);
        var hours = minutes / 60 % 24;
        var mins = minutes % 60;
        return days > 0 ? $"{days} d {hours} h" : mins == 0 ? $"{hours} h" : $"{hours} h {mins} min";
    }
}

/// <summary>A name and a value.</summary>
public sealed record CarrierFact(string Name, string Value);

/// <summary>One line of the capacity card: tonnes and the share of the carrier.</summary>
public sealed record CapacityRow(string Text, double Fraction)
{
    public static readonly CapacityRow Empty = new("", 0);
    public static CapacityRow Of(int tonnes, int total) => new($"{tonnes:#,0} t", total > 0 ? tonnes / (double)total : 0);
}

/// <summary>One crew role on the services card.</summary>
public sealed class CarrierServiceRow(CarrierCrewRole role)
{
    public string Name { get; } = role.Name;
    public string CrewName { get; } = role.CrewName ?? "";
    public bool IsActive { get; } = role.Activated && !role.Suspended;
    public bool IsSuspended { get; } = role.Activated && role.Suspended;
    public bool IsOff { get; } = !role.Activated;
    public string StateText => IsActive ? "ACTIVE" : IsSuspended ? "SUSPENDED" : "NOT INSTALLED";
}

/// <summary>One market order.</summary>
public sealed class OrderRow(CarrierOrder o)
{
    public string Name { get; } = o.Name;
    public bool IsBuying { get; } = o.Buying is not null;
    public bool IsSelling { get; } = o.Selling is not null;
    public string KindText => IsBuying ? "BUYING" : IsSelling ? "SELLING" : "";
    public string AmountText { get; } = (o.Buying ?? o.Selling) is { } n ? $"{n:#,0} t" : "";
    public string PriceText { get; } = o.Price is { } p ? Format.Credits(p) : "";
    public string TotalText { get; } = o.Price is { } p && (o.Buying ?? o.Selling) is { } n ? Format.CreditsShort(p * n) : "";
    public bool BlackMarket { get; } = o.BlackMarket;
    public string SetText { get; } = Format.Ago(o.Set);
}

/// <summary>One jump.</summary>
public sealed class JumpRow(CarrierJumpRecord j)
{
    public string TimeText { get; } = j.Time.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
    public string System { get; } = j.System;
    public string Body { get; } = j.Body ?? "";
    public string From { get; } = j.From ?? "";
    public bool HasFrom => From.Length > 0;
}

/// <summary>One line of the log.</summary>
public sealed class LogRow(CarrierLogEntry e)
{
    public string TimeText { get; } = e.Time.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
    public string KindText { get; } = e.Kind switch
    {
        CarrierLogKind.Bought => "BOUGHT",
        CarrierLogKind.Jump => "JUMP",
        CarrierLogKind.JumpCancelled => "JUMP",
        CarrierLogKind.Bank => "BANK",
        CarrierLogKind.Tritium => "TRITIUM",
        CarrierLogKind.Service => "SERVICE",
        CarrierLogKind.Docking => "DOCKING",
        CarrierLogKind.Pack => "PACK",
        CarrierLogKind.Order => "ORDER",
        CarrierLogKind.Name => "NAME",
        _ => "DECOMMISSION",
    };
    public string Text { get; } = e.Text;
    public string CreditsText { get; } = e.Credits is { } c and not 0 ? (c > 0 ? "+" : "−") + Format.CreditsShort(Math.Abs(c)) : "";
    public bool IsIn { get; } = e.Credits > 0;
    public bool IsOut { get; } = e.Credits < 0;
}
