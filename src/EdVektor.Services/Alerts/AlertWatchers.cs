using System.Globalization;
using EdVektor.Journal;
using EdVektor.Services.Systems;

namespace EdVektor.Services.Alerts;

/// <summary>
/// Finds what is worth an alert in the system you are in: a valuable body, biological signals, a species analysed,
/// every body found. Each thing is told once. Hand it the system after every change; <see cref="Seed"/> it with what
/// was there before the app was looking (the journal history), so old finds are not told again at start.
/// </summary>
/// <remarks>Not thread-safe; the app calls it on the UI thread.</remarks>
public sealed class ExplorationAlerts
{
    private readonly HashSet<string> _said = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _seen = new(StringComparer.Ordinal);

    /// <summary>Takes in what is there now without telling it.</summary>
    public void Seed(SystemScan? system, long highValue)
    {
        if (system is not null) Check(system, highValue, _ => true, DateTimeOffset.UtcNow);
    }

    /// <summary>What is new to tell about <paramref name="system"/>. <paramref name="wants"/> says which kinds are on.</summary>
    public List<Alert> Check(SystemScan system, long highValue, Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        var alerts = new List<Alert>();
        var sys = system.Address?.ToString() ?? system.Name;
        foreach (var body in system.Bodies.Values)
        {
            if (!body.IsScanned) continue;
            var key = sys + "|" + body.BodyId;
            // The value (with the exobiology prediction) is only worked out again when something about the body changed.
            var signature = $"{body.Mapped}|{body.BioSignals}|{body.Genuses.Count}|{body.Signals.Count}|{body.Organics.Count}|" +
                            body.Organics.Values.Count(o => o.Stage == 3);
            if (_seen.TryGetValue(key, out var was) && was == signature) continue;
            _seen[key] = signature;

            var name = AlertWords.BodyShort(body.Name, system.Name);
            var valuable = body.TotalValue >= highValue;
            if (body.BioSignals > 0)
            {
                // A bio planet is told as a bio alert, with what mapping it adds (WeeRuz 2026-11-24: "worth 9.9 million
                // when mapped" hid that most of it is the biology, which has to be sampled). One alert, never two.
                var kind = wants(AlertKind.BioSignals) ? AlertKind.BioSignals
                    : valuable && wants(AlertKind.ValuableBody) ? AlertKind.ValuableBody : (AlertKind?)null;
                if (kind is { } k && !_said.Contains(key + "|b"))
                {
                    _said.Add(key + "|b");
                    _said.Add(key + "|v");
                    alerts.Add(Bio(body, name, now, k, valuable));
                }
            }
            else if (!_said.Contains(key + "|v") && wants(AlertKind.ValuableBody) && valuable)
            {
                _said.Add(key + "|v");
                alerts.Add(Valuable(body, name, now));
            }

            foreach (var o in body.Organics.Values.Where(o => o.Stage == 3))
            {
                if (!_said.Add(key + "|o|" + o.Species)) continue;
                if (wants(AlertKind.SpeciesAnalysed)) alerts.Add(Analysed(body, o, name, now));
            }
        }

        if (system.AllBodiesFound && !_said.Contains(sys + "|all") && wants(AlertKind.AllBodiesFound))
        {
            _said.Add(sys + "|all");
            alerts.Add(AllFound(system, now));
        }
        return alerts;
    }

    internal static Alert Valuable(ScannedBody body, string name, DateTimeOffset now)
    {
        var type = AlertWords.BodyType(body);
        var unmapped = body.IsPlanet && !body.Mapped && body.MappedValue is { } m && m > body.Value;
        var notes = new List<string>();
        if (body.FirstDiscovery) notes.Add("first discovery");
        if (body.IsPlanet && !body.WasMapped && !body.Mapped) notes.Add("not mapped by anyone");
        else if (unmapped) notes.Add("not mapped");
        if (body.BioSignals > 0) notes.Add(body.BioSignals == 1 ? "1 bio signal" : $"{body.BioSignals} bio signals");
        if (body.Landable && body.WasFootfalled == false) notes.Add("no footfall yet");
        var value = body.TotalValue;
        var speech = $"{type}, {name}. Worth about {AlertWords.Spoken(value)}{(unmapped ? " when mapped" : "")}.";
        if (body.BioSignals > 0) speech += body.BioSignals == 1 ? " 1 biological signal." : $" {body.BioSignals} biological signals.";
        return new Alert(AlertKind.ValuableBody, $"{type} · {name}", Sentence(notes), speech, AlertTone.Gold,
            AlertWords.Credits(value), now);
    }

    /// <summary>
    /// Biological signals on a body, and what it is likely worth mapped and sampled, as one sum. <paramref name="valuable"/>: the whole body is over the high value line (gold).
    /// </summary>
    internal static Alert Bio(ScannedBody body, string name, DateTimeOffset now,
        AlertKind? kind = null, bool valuable = false)
    {
        var n = body.BioSignals;
        var signals = n == 1 ? "1 biological signal" : $"{n} biological signals";
        var notes = new List<string> { AlertWords.BodyType(body) };
        if (body.Genuses.Count > 0) notes.Add(string.Join(", ", body.Genuses));
        if (body.FirstDiscovery) notes.Add("first discovery");
        if (body.WasFootfalled == false) notes.Add("no footfall yet");
        var estimate = body.BioEstimate + body.BioValue;
        var unmapped = body.IsPlanet && !body.Mapped && body.MappedValue is { } m && m > body.Value;
        var map = unmapped ? body.MappedValue!.Value : 0;
        // One sum: the planet has to be mapped to find the biology anyway (WeeRuz 2026-11-25).
        var total = estimate + map;
        var speech = $"{signals} on {name}." +
                     (total > 0 ? $" Likely worth {AlertWords.Spoken(total)}{(unmapped ? " mapped and sampled" : " sampled")}." : "");
        return new Alert(kind ?? AlertKind.BioSignals, $"{(n == 1 ? "1 bio signal" : $"{n} bio signals")} · {name}", Sentence(notes), speech,
            valuable ? AlertTone.Gold : AlertTone.Good, total > 0 ? "≈" + AlertWords.Credits(total) : null, now);
    }

    internal static Alert Analysed(ScannedBody body, OrganicProgress o, string name, DateTimeOffset now)
    {
        var first = body.WasFootfalled == false;
        var value = (ExobiologyValue.Of(o.Species) ?? 0) * (first ? 5 : 1);
        var text = name + (first ? " · first footfall ×5" : "");
        var speech = $"{o.Species} analysed." + (value > 0 ? $" Worth {AlertWords.Spoken(value)}{(first ? " with first footfall" : "")}." : "");
        return new Alert(AlertKind.SpeciesAnalysed, o.Species + " analysed", text, speech, AlertTone.Good,
            value > 0 ? AlertWords.Credits(value) : null, now);
    }

    internal static Alert AllFound(SystemScan system, DateTimeOffset now)
    {
        var n = system.BodyCount ?? system.ScannedCount;
        var value = system.Scanned.Sum(b => b.TotalValue) + (system.BodyCount is { } c ? 1000L * c : 0);
        var title = n == 1 ? "1 body found" : $"All {n} bodies found";
        var speech = $"{title}. The system is worth about {AlertWords.Spoken(value)}.";
        return new Alert(AlertKind.AllBodiesFound, title, system.Name, speech, AlertTone.Info, AlertWords.Credits(value), now);
    }

    private static string Sentence(List<string> parts)
    {
        var text = string.Join(" · ", parts.Where(p => p.Length > 0));
        return text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : "";
    }
}

/// <summary>
/// Warns about the next star on the route: one that can't be scooped, or a neutron star, white dwarf or black hole.
/// Told once each time the next stop changes (after a jump, or a new route).
/// </summary>
public sealed class RouteAlerts
{
    private string? _next;
    private string? _here;

    /// <summary>Takes in the next stop and the stop you are at without telling them (at start).</summary>
    public void Seed(RouteStop? next, RouteStop? here = null)
    {
        _next = next?.Name;
        _here = here?.Name;
    }

    /// <summary>
    /// You arrived at <paramref name="here"/>, a stop of the route (null when you are not at one): tells once per
    /// arrival when the planner marked it as a refuel stop.
    /// </summary>
    public Alert? Arrived(RouteStop? here, Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        if (string.Equals(here?.Name, _here, StringComparison.OrdinalIgnoreCase)) return null;
        _here = here?.Name;
        if (here is not { Hints.Refuel: true } || !wants(AlertKind.RefuelHere)) return null;
        var star = here.StarClass is { Length: > 0 } c ? AlertWords.StarName(c) : null;
        // The refuel can be at another star of the system: the main star need not be scoopable.
        if (star is not null && !here.IsScoopable && !here.IsNeutron && !here.IsWhiteDwarf)
            return new Alert(AlertKind.RefuelHere, "Refuel stop · find a star to scoop", $"{here.Name} · main star is {star}, not scoopable",
                "Refuel stop. The main star can't be scooped. Find another star to scoop.", AlertTone.Warn, null, now);
        return new Alert(AlertKind.RefuelHere, "Refuel stop · scoop here", star is null ? here.Name : $"{here.Name} · {star}",
            "Refuel stop. Scoop the star here.", AlertTone.Warn, null, now);
    }

    public List<Alert> Check(RouteStop? next, Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        var alerts = new List<Alert>();
        if (string.Equals(next?.Name, _next, StringComparison.OrdinalIgnoreCase)) return alerts;
        _next = next?.Name;
        if (next is null) return alerts;

        var special = next.IsNeutron ? "N" : AlertWords.IsSpecial(next.StarClass) ? next.StarClass : null;
        if (special is not null && wants(AlertKind.SpecialStar))
        {
            var star = AlertWords.StarName(special);
            alerts.Add(new Alert(AlertKind.SpecialStar, star + " next", next.Name, $"{star} next. Not scoopable.",
                AlertTone.Warn, null, now));
        }
        else if (next.StarClass is { Length: > 0 } || next.Hints is not null)
        {
            // A planned refuel stop has a star to scoop somewhere in the system: Arrived tells about it.
            if (!next.IsScoopable && next.Hints?.Refuel != true && wants(AlertKind.NotScoopable))
            {
                var star = special is not null ? AlertWords.StarName(special) : next.StarClass is { Length: > 0 } c ? AlertWords.StarName(c) : null;
                var speech = star is null ? "Next star is not scoopable."
                    : special is not null ? $"Next star is {AlertWords.A(star.ToLowerInvariant())}. Not scoopable."
                    : $"Next star is not scoopable. {star}.";
                alerts.Add(new Alert(AlertKind.NotScoopable, "Next star can't be scooped", star is null ? next.Name : $"{star} · {next.Name}",
                    speech, AlertTone.Warn, null, now));
            }
        }
        return alerts;
    }
}

/// <summary>
/// Tells, once per system, when Spansh counts more bodies in the system you are in than EDSM lists: your scans there
/// would fill EDSM in. Both databases must have answered (cached answers only; nothing is asked for this alert).
/// </summary>
public sealed class LookupAlerts
{
    private readonly HashSet<string> _told = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The alert for <paramref name="system"/> given what EDSM and Spansh said; null when there is none to give.</summary>
    public Alert? Check(string system, long? address, EdsmSystem? edsm, SpanshSystem? spansh, Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        if (!BodyKnowledge.SpanshKnowsMore(edsm, spansh) || !wants(AlertKind.SpanshKnowsMore)) return null;
        var theirs = spansh!.BodyCount!.Value;
        var ours = edsm!.Known ? edsm.Bodies : 0;
        // Told once for these numbers; told again if Spansh learns of still more.
        var key = $"{address?.ToString(CultureInfo.InvariantCulture) ?? system}|{theirs}|{ours}";
        if (!_told.Add(key)) return null;
        if (_told.Count > 500) _told.Clear();
        var more = theirs - ours;
        var text = edsm.Known
            ? $"{system} · Spansh {theirs} bodies, EDSM {ours} · consider scanning the system"
            : $"{system} · Spansh {theirs} bodies, EDSM has none · consider scanning the system";
        var speech = edsm.Known
            ? $"Spansh knows {theirs} {(theirs == 1 ? "body" : "bodies")} here, EDSM only {ours}. Consider scanning the system."
            : $"Spansh knows {theirs} {(theirs == 1 ? "body" : "bodies")} here, EDSM has none. Consider scanning the system.";
        return new Alert(AlertKind.SpanshKnowsMore, "Spansh knows more bodies than EDSM", text, speech, AlertTone.Warn,
            "+" + more.ToString(CultureInfo.InvariantCulture), now);
    }

    /// <summary>The alert for <paramref name="system"/> when EDSM lists bodies Spansh does not have; told once per numbers.</summary>
    public Alert? CheckSpanshLacks(string system, long? address, EdsmSystem? edsm, SpanshSystem? spansh, Func<AlertKind, bool> wants, DateTimeOffset now)
    {
        if (!BodyKnowledge.EdsmKnowsMore(edsm, spansh) || !wants(AlertKind.SpanshLacksBodies)) return null;
        var theirs = edsm!.Bodies;
        var ours = spansh!.BodyCount ?? 0;
        var key = $"lacks|{address?.ToString(CultureInfo.InvariantCulture) ?? system}|{theirs}|{ours}";
        if (!_told.Add(key)) return null;
        if (_told.Count > 500) _told.Clear();
        var noun = theirs == 1 ? "body" : "bodies";
        var text = ours == 0
            ? $"{system} · EDSM {theirs} {noun}, Spansh none yet · consider scanning the system"
            : $"{system} · EDSM {theirs} {noun}, Spansh {ours} · consider scanning the system";
        var speech = ours == 0
            ? $"EDSM knows {theirs} {noun} here, Spansh none. Consider scanning the system."
            : $"EDSM knows {theirs} {noun} here, Spansh only {ours}. Consider scanning the system.";
        return new Alert(AlertKind.SpanshLacksBodies, "EDSM knows more bodies than Spansh", text, speech, AlertTone.Warn,
            "+" + (theirs - ours).ToString(CultureInfo.InvariantCulture), now);
    }
}
