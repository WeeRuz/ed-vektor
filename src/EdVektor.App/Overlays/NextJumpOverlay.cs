using Avalonia;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the Next jump overlay shows: the system the game is aimed at (its target, <see cref="RouteService.Target"/>:
/// Status.json Destination, else the last FSDTarget), its star and whether it can be scooped, and what EDSM and
/// Spansh know about it. With no target it shows the route's next stop (WeeRuz 2026-12-13); jump
/// to another star in between and it shows that star. The Route overlay shares this object: the jumps and light
/// years left and the stars after it, from the target on when it is on the route.
/// Layout: Overlays/Layouts/next-jump.axaml.
/// </summary>
public sealed class NextJumpOverlay : ObservableObject
{
    public const string Key = "next-jump";

    public static readonly OverlayDefinition Definition = new(Key, "Next jump",
        "The next system on your route: its star, scoopable or not, the jump, who found it and whether you have been there.",
        "next-jump.axaml", new Point(0.03, 0.30), IconKey: "Icon.Navigation",
        DefaultModes: [EdVektor.Journal.GameMode.Space, EdVektor.Journal.GameMode.Supercruise, EdVektor.Journal.GameMode.GalaxyMap],
        IsEmpty: d => ((NextJumpOverlay)d).HasNoNext);

    /// <summary>How many stars of the route, from the next jump on, are shown as dots.</summary>
    public const int AheadCount = 8;

    private readonly RouteService _routes;
    private readonly JournalService _journal;
    private readonly Connections _connections;
    private EdVektor.Services.Spansh.ShipProfile? _ship;
    private double _boost = 1;

    public NextJumpOverlay(RouteService routes, JournalService journal, Connections connections)
    {
        _routes = routes;
        _journal = journal;
        _connections = connections;
        ReadShip();
        ReadBoost();
        journal.HistoryLoaded += _ =>
        {
            ReadShip();
            ReadBoost();
            RaiseRange();
        };
        journal.LiveEntries += entries =>
        {
            foreach (var e in entries)
                switch (e.Event)
                {
                    case "Loadout": ReadShip(); break;
                    case "JetConeBoost": _boost = BoostOf(e); break;
                    case "FSDJump": _boost = 1; break;
                }
            RaiseRange();
        };
        journal.ShipChanged += RaiseRange; // fuel and cargo change the range
        routes.Changed += Rebuild;
        routes.LookupsChanged += () =>
        {
            Next?.Refresh();
            RaiseLookups();
        };
        Rebuild();
    }

    /// <summary>The next stop as Route's list has it (EDSM, Spansh, your visits); null when there is none.</summary>
    public RouteStopRow? Next { get; private set; }

    public bool HasNext => Next is not null;
    public bool HasNoNext => Next is null;

    /// <summary>Why there is no next jump.</summary>
    public string EmptyText => !_routes.IsReady ? "Reading the journal…" : "No target or route";

    /// <summary>The route has stops ahead (the Route overlay).</summary>
    public bool HasRoute => RouteLeft.Count > 0;
    public bool HasNoRoute => !HasRoute;

    /// <summary>Why the Route overlay has nothing.</summary>
    public string RouteEmptyText => !_routes.IsReady ? "Reading the journal…"
        : _routes.Active.IsEmpty ? "No route plotted"
        : "Arrived at " + _routes.Active.Stops[^1].Name;

    /// <summary>The route's stops still to go: from the target on when the game is aimed at a stop on it.</summary>
    private IReadOnlyList<RouteStop> RouteLeft { get; set; } = [];

    public string Name => Next?.Name ?? "";

    /// <summary>"K", "DA", "N"... the star class as the game writes it, short.</summary>
    public string StarClass => Next?.Stop.StarClass switch
    {
        null or "" => Next?.Stop.IsNeutron == true ? "N" : "?",
        "SupermassiveBlackHole" => "SMBH",
        var c when c.Contains('_') => c[..c.IndexOf('_')],
        var c => c,
    };

    public string StarText => Next is null ? "" : Next.StarText is { Length: > 0 } s ? s : "Star not known";

    public bool IsScoopable => Next?.Stop.IsScoopable == true;
    public bool IsBoost => Next?.IsBoost == true;
    public bool IsNotScoopable => Next is not null && !IsScoopable && !IsBoost && !IsRefuel && Next.Stop.StarClass is { Length: > 0 };

    /// <summary>The planner says: refuel at this (the next) system.</summary>
    public bool IsRefuel => Next?.IsRefuel == true;

    public string ScoopText => Next is null ? ""
        : IsRefuel ? (Next.Stop.IsScoopable || Next.Stop.StarClass is not { Length: > 0 } ? "REFUEL STOP" : "REFUEL STOP · OTHER STAR")
        : Next.Stop.IsNeutron ? "NEUTRON · BOOST"
        : Next.Stop.IsWhiteDwarf ? "WHITE DWARF · BOOST"
        : IsScoopable ? "SCOOPABLE"
        : Next.Stop.StarClass is { Length: > 0 } ? "NOT SCOOPABLE"
        : "";

    public string JumpText => Next?.JumpText ?? "";

    /// <summary>"12 jumps left", "Last jump", "Loop, 5 stops".</summary>
    public string JumpsLeftText
    {
        get
        {
            var n = RouteLeft.Count;
            if (_routes.IsLoop) return n == 1 ? "Loop · 1 stop" : $"Loop · {n} stops";
            return n <= 1 ? "Last jump" : $"{n} jumps left";
        }
    }

    public string DistanceLeftText { get; private set; } = "";
    public bool HasDistanceLeft => DistanceLeftText.Length > 0;

    public string DestinationText => _routes.IsLoop || _routes.Active.IsEmpty ? "" : _routes.Active.Stops[^1].Name;
    public bool HasDestination => DestinationText.Length > 0 && RouteLeft.Count > 1;

    /// <summary>"In-game route", or the planner that made it.</summary>
    public string SourceText => _routes.Active.Source;

    // ---- EDSM, Spansh and you ----

    public string DiscovererText => Next?.DiscovererText ?? "";
    public bool HasDiscoverer => DiscovererText.Length > 0;
    public bool IsOtherPlayer => Next?.IsOtherPlayer == true;
    public bool IsYou => Next?.IsYou == true;
    public bool IsUnknownToBoth => Next?.IsUnknownToBoth == true;

    /// <summary>"12 bodies" on EDSM, "Not on EDSM", "checking…".</summary>
    public string BodiesText => Next is null || !_routes.Lookup.EdsmOn ? "" : "EDSM " + Next.EdsmText;
    public bool HasBodies => BodiesText.Length > 0;
    public bool IsMissingBodies => Next?.IsEdsmMissingBodies == true;

    public string VisitText => Next?.VisitText ?? "";
    public bool IsNewToYou => Next is not null && !Next.IsVisited;

    // ---- Jump range ----

    private double? RangeLy
    {
        get
        {
            if (_ship is not { } ship) return null;
            var now = _journal.Ship;
            var range = ship.JumpRange(now?.FuelMain ?? ship.TankSize, now?.Cargo ?? 0) * _boost;
            return range > 0 ? range : null;
        }
    }

    public bool HasJumpRange => RangeLy is not null;

    /// <summary>"Range 52.3 ly": with the fuel and cargo you have now; after a jet cone boost, the boosted range.</summary>
    public string JumpRangeText => RangeLy is { } r ? "Range " + r.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ly" : "";

    /// <summary>Jet cone boosted: the next jump is supercharged.</summary>
    public bool IsJumpBoosted => _boost > 1 && HasJumpRange;

    private void ReadShip() => _ship = CurrentShip.Read(_journal, _connections, out _);

    /// <summary>Boosted when the last jet cone boost is newer than the last jump.</summary>
    private void ReadBoost()
    {
        var entries = _journal.Entries;
        _boost = 1;
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].Event == "FSDJump") return;
            if (entries[i].Event != "JetConeBoost") continue;
            _boost = BoostOf(entries[i]);
            return;
        }
    }

    /// <summary>The multiplier of a JetConeBoost line (4 for a neutron star); 1 when it says nothing sensible.</summary>
    private static double BoostOf(JournalEntry entry)
    {
        if (JournalFiles.ReadLine(entry) is not { } line) return 1;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(line);
            return doc.RootElement.TryGetProperty("BoostValue", out var v) && v.TryGetDouble(out var d) && double.IsFinite(d) && d > 1 ? d : 4;
        }
        catch (System.Text.Json.JsonException)
        {
            return 4;
        }
    }

    private void RaiseRange()
    {
        OnPropertyChanged(nameof(HasJumpRange));
        OnPropertyChanged(nameof(JumpRangeText));
        OnPropertyChanged(nameof(IsJumpBoosted));
    }

    // ---- The stars after it ----

    public IReadOnlyList<AheadStar> Ahead { get; private set; } = [];
    public bool HasAhead => Ahead.Count > 0;

    /// <summary>"3 of the next 8 can't be scooped" when it matters.</summary>
    public string AheadText
    {
        get
        {
            if (Ahead.Count == 0) return "";
            var dry = Ahead.Count(a => !a.IsScoopable && !a.IsBoost && !a.IsRefuel && a.Known);
            var fuel = Ahead.Count(a => a.IsRefuel);
            var boost = Ahead.Count(a => a.IsBoost);
            // Neutron stars and white dwarfs are boost stars, not scoopable: never call them "scoopable".
            var text = dry > 0 ? $"next {Ahead.Count}: {dry} not scoopable"
                : boost == Ahead.Count ? $"next {Ahead.Count}: all boost main stars"
                : boost > 0 ? $"next {Ahead.Count}: all scoopable or boost"
                : $"next {Ahead.Count}: all scoopable";
            return fuel > 0 ? text + (fuel == 1 ? " · 1 refuel" : $" · {fuel} refuel") : text;
        }
    }

    private IReadOnlyList<RouteStop> Remaining => _routes.IsLoop ? [.. _routes.Ahead.Select(a => a.Stop)] : _routes.Remaining;

    private void Rebuild()
    {
        // The next jump: what the game is aimed at, else the route's next stop.
        if (_routes.IsReady && _routes.Target is { } target)
        {
            var from = _routes.Position is { } p ? new RouteStop("", null, null, p) : null;
            // The jump from where you are (when both places are known).
            Next = new RouteStopRow(target, Math.Max(_routes.TargetIndex, 0), from?.DistanceTo(target), false, true, true, true, _routes);
        }
        else if (_routes.IsReady && _routes.NextStop is { } nextStop)
        {
            // No target: the next stop of the route stands in (WeeRuz 2026-12-13).
            var from = _routes.Position is { } p ? new RouteStop("", null, null, p) : null;
            Next = new RouteStopRow(nextStop, Math.Max(_routes.CurrentIndex + 1, 0), from?.DistanceTo(nextStop), false, true, true, true, _routes);
        }
        else Next = null;

        // The route: from the target on when it is on the route, else as the route has it.
        var left = !_routes.IsReady ? []
            : !_routes.IsLoop && _routes.TargetIndex >= 0 ? _routes.Active.Stops.Skip(_routes.TargetIndex).ToList()
            : Remaining;
        RouteLeft = left;
        if (left.Count == 0)
        {
            Ahead = [];
            DistanceLeftText = "";
        }
        else
        {
            double total = 0;
            RouteStop? previous = _routes.Position is { } here ? new RouteStop("", null, null, here) : null;
            foreach (var stop in left)
            {
                if (previous?.DistanceTo(stop) is { } d) total += d;
                previous = stop;
            }
            DistanceLeftText = total > 0 ? NavigationViewModel.Ly(total) : "";
            // From the next jump on: the Route overlay has no big next star of its own (WeeRuz 2026-12-13: it shows the next star too).
            Ahead = [.. left.Take(AheadCount).Select(s => new AheadStar(s))];
        }
        foreach (var n in new[]
                 {
                     nameof(Next), nameof(HasNext), nameof(HasNoNext), nameof(EmptyText), nameof(Name), nameof(StarClass), nameof(StarText),
                     nameof(IsScoopable), nameof(IsBoost), nameof(IsNotScoopable), nameof(IsRefuel), nameof(ScoopText), nameof(JumpText),
                     nameof(JumpsLeftText), nameof(DistanceLeftText), nameof(HasDistanceLeft), nameof(DestinationText), nameof(HasDestination),
                     nameof(SourceText), nameof(VisitText), nameof(IsNewToYou), nameof(Ahead), nameof(HasAhead), nameof(AheadText),
                     nameof(HasRoute), nameof(HasNoRoute), nameof(RouteEmptyText),
                 })
            OnPropertyChanged(n);
        RaiseLookups();
    }

    private void RaiseLookups()
    {
        foreach (var n in new[]
                 {
                     nameof(DiscovererText), nameof(HasDiscoverer), nameof(IsOtherPlayer), nameof(IsYou), nameof(IsUnknownToBoth),
                     nameof(BodiesText), nameof(HasBodies), nameof(IsMissingBodies),
                 })
            OnPropertyChanged(n);
    }
}

/// <summary>
/// The Route overlay: jumps and light years left, the stars of the route from the next jump on and where it ends. It shows
/// the same data as Next jump (a <see cref="NextJumpOverlay"/>) with its own layout, Overlays/Layouts/route.axaml.
/// </summary>
public static class RouteOverlay
{
    public const string Key = "route";

    public static readonly OverlayDefinition Definition = new(Key, "Route",
        "The route you are on: jumps and light years left, the stars ahead (scoopable or not) and where it ends.",
        "route.axaml", new Point(0.03, 0.45), IconKey: "Icon.Navigation",
        DefaultModes: [EdVektor.Journal.GameMode.Space, EdVektor.Journal.GameMode.Supercruise, EdVektor.Journal.GameMode.GalaxyMap],
        IsEmpty: d => ((NextJumpOverlay)d).HasNoRoute, HidesWhenEmpty: true);
}

/// <summary>One star further down the route, drawn as a small marker.</summary>
public sealed class AheadStar(RouteStop stop)
{
    public string Name => stop.Name;
    public bool Known => stop.StarClass is { Length: > 0 } || stop.Hints is not null;
    public bool IsScoopable => stop.IsScoopable;
    public bool IsBoost => stop.IsNeutron || stop.IsWhiteDwarf;
    public bool IsNotScoopable => Known && !IsScoopable && !IsBoost && !IsRefuel;
    public bool IsRefuel => stop.Hints?.Refuel == true;
    public string Letter => stop.StarClass switch
    {
        null or "" => stop.IsNeutron ? "N" : "·",
        "SupermassiveBlackHole" => "BH",
        var c when c.Contains('_') => c[..1],
        var c when c.Length > 2 => c[..2],
        var c => c,
    };
    public string Tip => stop.Name + (stop.StarClass is { Length: > 0 } c ? " · " + RouteStopRow.StarName(c) : "") + (IsRefuel ? " · refuel stop" : "");
}
