using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EdVektor.Journal;
using EdVektor.Services.Systems;

namespace EdVektor.Services.Alerts;

/// <summary>
/// An alert you made yourself (System › Alerts › Make your own alert): WHEN one of these journal events comes, THEN show
/// and say a line with values filled in. "Mapped {1} {2}, worth {3}." with {1} = system name, {2} = body name, {3} =
/// body value. Saved with the alert settings; its toast and voice switches are the same as the built-in alerts'.
/// </summary>
public sealed class CustomAlertDef
{
    /// <summary>Stable id (the key of its switches: "custom:" + id).</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

    /// <summary>Its name: the toast's heading and the name in the list.</summary>
    public string Name { get; set; } = "";

    /// <summary>The journal events it listens to, as typed: "{SAAScanComplete}", "Scan, FSSAllBodiesFound".</summary>
    public string When { get; set; } = "";

    /// <summary>The line, with {1}, {2}... where values go. The toast shows it and the voice says it.</summary>
    public string Text { get; set; } = "";

    /// <summary>What the voice says instead, when it should say something else; empty: the voice says <see cref="Text"/>.</summary>
    public string Speech { get; set; } = "";

    /// <summary>What goes in {1}, {2}...: Vars[0] is {1}.</summary>
    public List<CustomVar> Vars { get; set; } = [];

    /// <summary>The toast's colour.</summary>
    public AlertTone Tone { get; set; } = AlertTone.Info;

    /// <summary>
    /// Only told when these hold; empty: always. Each after the first says <see cref="ConditionJoin.And"/> or
    /// <see cref="ConditionJoin.Or"/> to the one before; "or" starts a new group, every condition in one group has to
    /// hold, and the alert comes when any group holds ("A and B, or C" = A with B, or C alone).
    /// </summary>
    public List<CustomCondition> Conditions { get; set; } = [];

    /// <summary>The single "only if" of alerts saved before there were several; moved into <see cref="Conditions"/> on load.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CustomCondition? Condition { get; set; }

    /// <summary>The kind it fires as (its switches, its group in the log).</summary>
    public AlertKind Kind => new(KeyOf(Id), "Custom", Name.Length > 0 ? Name : "Own alert", "\"" + Text + "\"", true, true);

    public static string KeyOf(string id) => "custom:" + id;

    /// <summary>The events in <see cref="When"/>, without braces.</summary>
    public IReadOnlyList<string> Events => CustomTemplate.Events(When);

    public CustomAlertDef Copy() => new()
    {
        Id = Id, Name = Name, When = When, Text = Text, Speech = Speech, Tone = Tone,
        Vars = [.. Vars.Select(v => v.Copy())],
        Conditions = [.. Conditions.Select(c => c.Copy())],
    };

    public CustomAlertDef Normalize()
    {
        Id = string.IsNullOrWhiteSpace(Id) ? Guid.NewGuid().ToString("N")[..10] : Id;
        Name ??= "";
        When ??= "";
        Text ??= "";
        Speech ??= "";
        Vars ??= [];
        Vars.RemoveAll(v => v is null);
        foreach (var v in Vars) v.Normalize();
        if (!Enum.IsDefined(Tone)) Tone = AlertTone.Info;
        Conditions ??= [];
        if (Condition is { } old)
        {
            if (Conditions.Count == 0) Conditions.Add(old);
            Condition = null;
        }
        Conditions.RemoveAll(c => c is null);
        foreach (var c in Conditions) c.Normalize();
        return this;
    }

    /// <summary>
    /// Cleans the two lines that are shown and spoken (<see cref="CustomTemplate.Sanitize"/>): done before the preview
    /// and before it is kept among the alerts.
    /// </summary>
    public CustomAlertDef Clean()
    {
        Text = CustomTemplate.Sanitize(Text);
        Speech = CustomTemplate.Sanitize(Speech);
        return this;
    }
}

/// <summary>What goes in one {n}: a variable, and the field name for "Event field".</summary>
public sealed class CustomVar
{
    /// <summary>The variable's key (<see cref="AlertVariable.Key"/>).</summary>
    public string Key { get; set; } = AlertVariables.EventName;

    /// <summary>The journal field, for variables that read one ("ProbesUsed").</summary>
    public string Field { get; set; } = "";

    /// <summary>
    /// How many decimals a number from Event field shows: null = up to two (as before), 0-6 that many,
    /// <see cref="AllDecimals"/> every decimal the journal has.
    /// </summary>
    public int? Decimals { get; set; }

    public const int AllDecimals = -1;

    public CustomVar Copy() => new() { Key = Key, Field = Field, Decimals = Decimals };

    public void Normalize()
    {
        Key = string.IsNullOrWhiteSpace(Key) ? AlertVariables.EventName : Key;
        Field = (Field ?? "").Trim().Trim('{', '}').Trim();
        if (Decimals is < AllDecimals or > 6) Decimals = null;
    }
}

public enum CompareOp
{
    /// <summary>The number is bigger than the value.</summary>
    Above,
    /// <summary>The number is smaller than the value.</summary>
    Below,
    /// <summary>The text (or number) is the value.</summary>
    Is,
    /// <summary>The text is not the value.</summary>
    IsNot,
    /// <summary>The text has the value in it.</summary>
    Contains,
    /// <summary>A yes/no variable says yes.</summary>
    IsYes,
    /// <summary>A yes/no variable says no.</summary>
    IsNo,
}

/// <summary>How a condition joins the one before it.</summary>
public enum ConditionJoin
{
    /// <summary>Both have to hold.</summary>
    And,
    /// <summary>Either: starts a new group (every condition in a group has to hold, any one group is enough).</summary>
    Or,
}

/// <summary>"Only if {variable} is above 1M".</summary>
public sealed class CustomCondition
{
    public CustomVar Var { get; set; } = new();
    public CompareOp Op { get; set; } = CompareOp.Above;
    public string Value { get; set; } = "";

    /// <summary>Compare with this variable instead of <see cref="Value"/> (e.g. bodies on EDSM is above bodies on Spansh); null: the typed value.</summary>
    public CustomVar? Other { get; set; }

    /// <summary>How it joins the condition before it (not used by the first).</summary>
    public ConditionJoin Join { get; set; } = ConditionJoin.And;

    public CustomCondition Copy() => new() { Var = Var.Copy(), Op = Op, Value = Value, Other = Other?.Copy(), Join = Join };

    public void Normalize()
    {
        Var ??= new CustomVar();
        Var.Normalize();
        Value ??= "";
        Other?.Normalize();
        if (!Enum.IsDefined(Op)) Op = CompareOp.Above;
        if (!Enum.IsDefined(Join)) Join = ConditionJoin.And;
    }

    /// <summary>
    /// Whether it holds for <paramref name="value"/> (a missing value never holds). <paramref name="other"/> is what
    /// the compared-with variable reads, used when <see cref="Other"/> is set (a missing one never holds either).
    /// </summary>
    public bool Holds(VarValue? value, VarValue? other = null)
    {
        if (value is not { } v) return false;
        if (Op is CompareOp.IsYes) return v.Yes == true;
        if (Op is CompareOp.IsNo) return v.Yes == false;
        double? num;
        string raw, text;
        if (Other is not null)
        {
            if (other is not { } o) return false;
            num = o.Number;
            raw = o.Raw.Trim();
            text = o.Text.Trim();
        }
        else
        {
            num = CustomTemplate.ParseNumber(Value);
            raw = text = Value.Trim();
        }
        switch (Op)
        {
            case CompareOp.Above: return v.Number is { } a && num is { } b && a > b;
            case CompareOp.Below: return v.Number is { } c && num is { } d && c < d;
            case CompareOp.Is:
                if (v.Number is { } n && num is { } m) return Math.Abs(n - m) < 1e-9;
                return string.Equals(v.Raw.Trim(), raw, StringComparison.OrdinalIgnoreCase)
                       || string.Equals(v.Text.Trim(), text, StringComparison.OrdinalIgnoreCase);
            case CompareOp.IsNot:
                return !new CustomCondition { Var = Var, Op = CompareOp.Is, Value = Value, Other = Other }.Holds(v, other);
            case CompareOp.Contains:
                return raw.Length > 0 && (v.Raw.Contains(raw, StringComparison.OrdinalIgnoreCase)
                                          || v.Text.Contains(text, StringComparison.OrdinalIgnoreCase));
        }
        return false;
    }
}

/// <summary>
/// A filled-in value: <see cref="Text"/> for the toast ("2.4M CR"), <see cref="Spoken"/> for the voice ("2.4 million"),
/// the number behind it for conditions, and yes/no for yes/no values.
/// </summary>
public readonly record struct VarValue(string Text, string Spoken, double? Number = null, bool? Yes = null)
{
    /// <summary>The value as the journal (or the app) has it, for "is" and "contains".</summary>
    public string Raw { get; init; } = Text;

    public static VarValue Of(string text) => new(text, text);
    public static VarValue Credits(long value) => new(AlertWords.Credits(value), AlertWords.Spoken(value), value) { Raw = value.ToString(CultureInfo.InvariantCulture) };
    public static VarValue Count(long value) => new(value.ToString("#,0", CultureInfo.InvariantCulture), value.ToString(CultureInfo.InvariantCulture), value);
    public static VarValue YesNo(bool yes) => new(yes ? "yes" : "no", yes ? "yes" : "no", yes ? 1 : 0, yes);
    public static VarValue Unit(double value, string format, string unit, string spokenUnit) =>
        new(value.ToString(format, CultureInfo.InvariantCulture) + " " + unit, value.ToString(format.Replace(",", ""), CultureInfo.InvariantCulture) + " " + spokenUnit, value);
}

/// <summary>What the app knows apart from the journal event and the system: the commander, the ship, the route.</summary>
public sealed record AlertFacts
{
    public string? Commander { get; init; }
    public long? Credits { get; init; }
    public string? Ship { get; init; }
    public long UnsoldCartographic { get; init; }
    public long UnsoldExobiology { get; init; }
    public int UnsoldSamples { get; init; }
    public string? NextSystem { get; init; }
    public string? NextStar { get; init; }
    public bool? NextScoopable { get; init; }
    public int? JumpsLeft { get; init; }
    public string? Destination { get; init; }
    public double? LightYearsLeft { get; init; }
    public long HighValue { get; init; } = 1_000_000;

    /// <summary>What EDSM said about the system you are in (cached; null when it has not answered).</summary>
    public EdVektor.Services.Systems.EdsmSystem? Edsm { get; init; }

    /// <summary>What Spansh said about the system you are in (cached; null when it has not answered).</summary>
    public EdVektor.Services.Systems.SpanshSystem? Spansh { get; init; }
}

/// <summary>Everything a variable can read when an event comes: the event, the system you are in and the app's facts.</summary>
public sealed class AlertContext
{
    public AlertContext(string eventName, DateTimeOffset time, JsonElement entry, SystemScan? system, AlertFacts? facts)
    {
        Event = eventName;
        Time = time;
        Entry = entry;
        System = system;
        Facts = facts ?? new AlertFacts();
        Body = FindBody(entry, system);
    }

    public string Event { get; }
    public DateTimeOffset Time { get; }
    public JsonElement Entry { get; }
    public SystemScan? System { get; }
    public AlertFacts Facts { get; }

    /// <summary>The body the event is about (BodyID, Body or BodyName), else the body the ship is at.</summary>
    public ScannedBody? Body { get; }

    private static ScannedBody? FindBody(JsonElement e, SystemScan? sys)
    {
        if (sys is null) return null;
        if (e.ValueKind == JsonValueKind.Object)
        {
            foreach (var idName in new[] { "BodyID", "Body", "BodyId" })
                if (e.TryGetProperty(idName, out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var n)
                    && sys.Bodies.TryGetValue(n, out var byId))
                    return byId;
            foreach (var nameField in new[] { "BodyName", "Body" })
                if (e.TryGetProperty(nameField, out var name) && name.ValueKind == JsonValueKind.String && name.GetString() is { Length: > 0 } s
                    && sys.Bodies.Values.FirstOrDefault(b => b.Name.Equals(s, StringComparison.OrdinalIgnoreCase)) is { } byName)
                    return byName;
        }
        return sys.ShipBodyId is { } ship && sys.Bodies.TryGetValue(ship, out var at) ? at : null;
    }

    /// <summary>A field of the event: "ProbesUsed"; nested with dots ("Signals.0.Count"). The _Localised text wins.</summary>
    public JsonElement? Field(string path)
    {
        if (Entry.ValueKind != JsonValueKind.Object || string.IsNullOrWhiteSpace(path)) return null;
        var parts = path.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries);
        var at = Entry;
        for (var i = 0; i < parts.Length; i++)
        {
            var p = parts[i];
            if (at.ValueKind == JsonValueKind.Object)
            {
                var last = i == parts.Length - 1;
                if (last && Prop(at, p + "_Localised") is { ValueKind: JsonValueKind.String } loc) return loc;
                if (Prop(at, p) is not { } next) return null;
                at = next;
            }
            else if (at.ValueKind == JsonValueKind.Array && int.TryParse(p, out var idx) && idx >= 0 && idx < at.GetArrayLength())
                at = at[idx];
            else return null;
        }
        return at;
    }

    /// <summary>
    /// The fields of the journal line that can go into Event field, as paths <see cref="Field"/> reads
    /// ("ProbesUsed", "Signals.0.Count"), with what each holds here. timestamp and event are left out, and so are the
    /// *_Localised twins (the plain name reads the localised text). Lists give their first three entries.
    /// </summary>
    public IReadOnlyList<EventFieldInfo> Fields()
    {
        var list = new List<EventFieldInfo>();
        if (Entry.ValueKind == JsonValueKind.Object) Walk(Entry, "", list);
        return list;
    }

    private const int MaxFields = 200;

    private void Walk(JsonElement at, string path, List<EventFieldInfo> list)
    {
        if (list.Count >= MaxFields) return;
        switch (at.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in at.EnumerateObject())
                {
                    if (path.Length == 0 && p.Name is "timestamp" or "event") continue;
                    if (p.Name.EndsWith("_Localised", StringComparison.Ordinal)) continue;
                    Walk(p.Value, path.Length == 0 ? p.Name : path + "." + p.Name, list);
                }
                break;
            case JsonValueKind.Array:
                var i = 0;
                foreach (var item in at.EnumerateArray())
                {
                    if (i == 3) break;
                    Walk(item, path + "." + i.ToString(CultureInfo.InvariantCulture), list);
                    i++;
                }
                break;
            default:
                var value = AlertVariables.Read(new CustomVar { Key = AlertVariables.EventField, Field = path }, this)?.Text ?? "";
                list.Add(new EventFieldInfo(path, value.Length > 40 ? value[..39] + "…" : value, at.ValueKind == JsonValueKind.Number));
                break;
        }
    }

    private static JsonElement? Prop(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var v)) return v;
        foreach (var p in obj.EnumerateObject())
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }
}

/// <summary>A field of a journal line: its path for Event field, and what it holds in your last such line.</summary>
public sealed record EventFieldInfo(string Path, string Example, bool IsNumber = false);

/// <summary>One value that can go into a {n}: from the event, the system, the body, the commander, the route or the clock.</summary>
/// <param name="Key">Stable id, saved in the alert.</param>
/// <param name="Group">"Event", "System", "Body", "Commander", "Route", "Time".</param>
/// <param name="Title">Its name in the list.</param>
/// <param name="Example">What it looks like.</param>
/// <param name="NeedsField">It reads the journal field you type (Event field).</param>
public sealed record AlertVariable(string Key, string Group, string Title, string Example, Func<AlertContext, string, VarValue?> Read, bool NeedsField = false)
{
    public string Label => Group + " › " + Title;
}

/// <summary>Every variable an own alert can use.</summary>
public static class AlertVariables
{
    public const string EventName = "event.name";
    public const string EventField = "event.field";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static AlertVariable V(string key, string group, string title, string example, Func<AlertContext, VarValue?> read) =>
        new(key, group, title, example, (c, _) => read(c));

    private static VarValue? B(AlertContext c, Func<ScannedBody, VarValue?> read) => c.Body is { } b ? read(b) : null;
    private static VarValue? S(AlertContext c, Func<SystemScan, VarValue?> read) => c.System is { } s ? read(s) : null;
    private static VarValue? Str(string? s) => s is { Length: > 0 } ? VarValue.Of(s) : null;

    public static readonly IReadOnlyList<AlertVariable> All =
    [
        // ---- The event ----
        V(EventName, "Event", "Event name", "SAAScanComplete", c => VarValue.Of(c.Event)),
        new(EventField, "Event", "Event field…", "any field of the event, e.g. ProbesUsed", (c, f) => FieldValue(c, f, credits: false), NeedsField: true),
        new("event.credits", "Event", "Event field as credits…", "TotalEarnings → 1.2M CR", (c, f) => FieldValue(c, f, credits: true), NeedsField: true),
        V("event.time", "Event", "Time of the event", "21:14", c => VarValue.Of(c.Time.ToLocalTime().ToString("HH:mm", Inv))),

        // ---- The system you are in ----
        V("system.name", "System", "System name", "Synuefe AB-C d1-2", c => S(c, s => VarValue.Of(s.Name))),
        V("system.mainstar", "System", "Main star", "K star",
            c => S(c, s => s.Bodies.Values.Where(b => b.IsStar).OrderBy(b => b.DistanceLs).FirstOrDefault() is { } st ? VarValue.Of(AlertWords.StarName(st.StarType)) : null)),
        V("system.bodies", "System", "Bodies in the system", "14", c => S(c, s => s.BodyCount is { } n ? VarValue.Count(n) : null)),
        V("system.scanned", "System", "Bodies scanned", "9", c => S(c, s => VarValue.Count(s.ScannedCount))),
        V("system.left", "System", "Bodies left to scan", "5", c => S(c, s => s.BodyCount is { } n ? VarValue.Count(Math.Max(0, n - s.ScannedCount)) : null)),
        V("system.allfound", "System", "Every body found", "yes", c => S(c, s => VarValue.YesNo(s.AllBodiesFound))),
        V("system.value", "System", "System value (as scanned)", "3.1M CR", c => S(c, s => VarValue.Credits(s.Value))),
        V("system.valuemapped", "System", "System value with all mapped", "12M CR", c => S(c, s => VarValue.Credits(s.ValueIfMapped))),
        V("system.total", "System", "System worth (mapping + bio)", "48M CR", c => S(c, s => VarValue.Credits(s.Scanned.Sum(b => b.TotalValue)))),
        V("system.bioplanets", "System", "Planets with bio signals", "2", c => S(c, s => VarValue.Count(s.Scanned.Count(b => b.BioSignals > 0)))),
        V("system.valuable", "System", "Valuable bodies", "3", c => S(c, s => VarValue.Count(s.Scanned.Count(b => b.TotalValue >= c.Facts.HighValue)))),
        V("system.signals", "System", "Signals (stations, carriers…)", "4", c => S(c, s => s.NonBodyCount is { } n ? VarValue.Count(n) : VarValue.Count(s.Signals.Count))),
        V("system.fromsol", "System", "Distance from Sol", "22,000 ly",
            c => S(c, s => s.Position is { } p ? VarValue.Unit(Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z), "#,0", "ly", "light years") : null)),
        V("system.fromsagA", "System", "Distance from Sagittarius A*", "3,400 ly",
            c => S(c, s => s.Position is { } p ? VarValue.Unit(Math.Sqrt(Sq(p.X - 25.21875) + Sq(p.Y + 20.90625) + Sq(p.Z - 25899.96875)), "#,0", "ly", "light years") : null)),

        // ---- The body the event is about ----
        V("body.name", "Body", "Body name", "Synuefe AB-C d1-2 A 3", c => B(c, b => VarValue.Of(b.Name))),
        V("body.short", "Body", "Body name, short", "A 3", c => B(c, b => VarValue.Of(c.System is { } s ? AlertWords.BodyShort(b.Name, s.Name) : b.Name))),
        V("body.type", "Body", "Body type", "Earth-like world", c => B(c, b => b.IsStar || b.IsPlanet ? VarValue.Of(AlertWords.BodyType(b)) : null)),
        V("body.value", "Body", "Body worth (mapping + bio)", "2.4M CR", c => B(c, b => b.IsScanned ? VarValue.Credits(b.TotalValue) : null)),
        V("body.mappedvalue", "Body", "Body value mapped", "2.4M CR", c => B(c, b => b.MappedValue is { } m ? VarValue.Credits(m) : b.IsScanned ? VarValue.Credits(b.Value) : null)),
        V("body.scanvalue", "Body", "Body value now", "650k CR", c => B(c, b => b.IsScanned ? VarValue.Credits(b.Value) : null)),
        V("body.biovalue", "Body", "Bio worth (likely + sampled)", "4M CR", c => B(c, b => VarValue.Credits(b.BioEstimate + b.BioValue))),
        V("body.valuable", "Body", "Over the high value amount", "yes", c => B(c, b => VarValue.YesNo(b.TotalValue >= c.Facts.HighValue))),
        V("body.bio", "Body", "Biological signals", "3", c => B(c, b => VarValue.Count(b.BioSignals))),
        V("body.geo", "Body", "Geological signals", "2", c => B(c, b => VarValue.Count(b.GeoSignals))),
        V("body.genera", "Body", "Genera found", "Bacterium, Stratum", c => B(c, b => b.Genuses.Count > 0 ? VarValue.Of(string.Join(", ", b.Genuses)) : null)),
        V("body.distance", "Body", "Distance from arrival", "1,234 ls", c => B(c, b => VarValue.Unit(b.DistanceLs, "#,0", "ls", "light seconds"))),
        V("body.gravity", "Body", "Gravity", "0.31 g", c => B(c, b => b.Gravity is { } g ? VarValue.Unit(g, "0.00", "g", "g") : null)),
        V("body.temperature", "Body", "Temperature", "250 K", c => B(c, b => b.TemperatureK is { } t ? VarValue.Unit(t, "#,0", "K", "kelvin") : null)),
        V("body.radius", "Body", "Radius", "3,500 km", c => B(c, b => b.RadiusKm > 0 ? VarValue.Unit(b.RadiusKm, "#,0", "km", "kilometres") : null)),
        V("body.atmosphere", "Body", "Atmosphere", "thin carbon dioxide atmosphere", c => B(c, b => VarValue.Of(b.Atmosphere.Length > 0 ? b.Atmosphere : "no atmosphere"))),
        V("body.volcanism", "Body", "Volcanism", "minor rocky magma volcanism", c => B(c, b => VarValue.Of(b.Volcanism.Length > 0 ? b.Volcanism : "no volcanism"))),
        V("body.landable", "Body", "Landable", "yes", c => B(c, b => VarValue.YesNo(b.Landable))),
        V("body.terraformable", "Body", "Terraformable", "yes", c => B(c, b => VarValue.YesNo(b.Terraformable))),
        V("body.firstdiscovery", "Body", "First discovered by you", "yes", c => B(c, b => VarValue.YesNo(b.FirstDiscovery))),
        V("body.unmapped", "Body", "Not mapped by anyone", "yes", c => B(c, b => VarValue.YesNo(!b.WasMapped && !b.Mapped))),
        V("body.firstmapped", "Body", "First mapped by you", "yes", c => B(c, b => VarValue.YesNo(b.Mapped && b.FirstMapping))),
        V("body.nofootfall", "Body", "No footfall yet", "yes", c => B(c, b => b.WasFootfalled is { } f ? VarValue.YesNo(!f) : null)),
        V("body.probes", "Body", "Probes used", "6", c => B(c, b => b.ProbesUsed is { } n ? VarValue.Count(n) : null)),
        V("body.target", "Body", "Probe target (efficient)", "7", c => B(c, b => b.EfficiencyTarget is { } n ? VarValue.Count(n) : null)),
        V("body.efficient", "Body", "Mapped efficiently", "yes", c => B(c, b => b.Mapped ? VarValue.YesNo(b.MappedEfficiently) : null)),
        V("body.rings", "Body", "Rings", "2", c => B(c, b => VarValue.Count(b.Rings.Count(r => !r.IsBelt)))),
        V("body.star", "Body", "Star class", "K", c => B(c, b => Str(b.StarType))),

        // ---- You ----
        V("cmdr.name", "Commander", "Commander name", "Jameson", c => Str(c.Facts.Commander)),
        V("cmdr.credits", "Commander", "Credits", "1.2B CR", c => c.Facts.Credits is { } cr ? VarValue.Credits(cr) : null),
        V("cmdr.ship", "Commander", "Ship", "Krait Phantom", c => Str(c.Facts.Ship)),
        V("cmdr.unsoldcarto", "Commander", "Unsold cartographic data", "48M CR", c => VarValue.Credits(c.Facts.UnsoldCartographic)),
        V("cmdr.unsoldexo", "Commander", "Unsold exobiology", "310M CR", c => VarValue.Credits(c.Facts.UnsoldExobiology)),
        V("cmdr.samples", "Commander", "Unsold samples", "12", c => VarValue.Count(c.Facts.UnsoldSamples)),
        V("cmdr.unsold", "Commander", "Unsold data in all", "358M CR", c => VarValue.Credits(c.Facts.UnsoldCartographic + c.Facts.UnsoldExobiology)),

        // ---- The route ----
        V("route.next", "Route", "Next system", "Synuefe AB-C d1-3", c => Str(c.Facts.NextSystem)),
        V("route.nextstar", "Route", "Next star", "T Tauri star", c => c.Facts.NextStar is { Length: > 0 } st ? VarValue.Of(AlertWords.StarName(st)) : null),
        V("route.scoopable", "Route", "Next star scoopable", "no", c => c.Facts.NextScoopable is { } sc ? VarValue.YesNo(sc) : null),
        V("route.jumps", "Route", "Jumps left", "12", c => c.Facts.JumpsLeft is { } j ? VarValue.Count(j) : null),
        V("route.destination", "Route", "Destination", "Colonia", c => Str(c.Facts.Destination)),
        V("route.ly", "Route", "Light years left", "486 ly", c => c.Facts.LightYearsLeft is { } ly ? VarValue.Unit(ly, "#,0", "ly", "light years") : null),

        // ---- What EDSM and Spansh said about the system you are in (answers already cached; no request is made for an alert) ----
        V("edsm.known", "EDSM & Spansh", "EDSM has the system", "yes", c => c.Facts.Edsm is { } e ? VarValue.YesNo(e.Known) : null),
        V("edsm.bodies", "EDSM & Spansh", "Bodies on EDSM", "3", c => c.Facts.Edsm is { } e ? VarValue.Count(e.Known ? e.Bodies : 0) : null),
        V("edsm.discoverer", "EDSM & Spansh", "Discoverer on EDSM", "Jameson",
            c => c.Facts.Edsm is { Discoverer: { Length: > 0 } who } ? VarValue.Of(who) : null),
        V("edsm.byyou", "EDSM & Spansh", "EDSM says you discovered it", "no",
            c => c.Facts.Edsm is { Discoverer: { Length: > 0 } who } && c.Facts.Commander is { Length: > 0 } me
                ? VarValue.YesNo(string.Equals(who, me, StringComparison.OrdinalIgnoreCase)) : null),
        V("edsm.discovered", "EDSM & Spansh", "Discovered on (EDSM)", "2026-03-14",
            c => c.Facts.Edsm is { Discovered: { } d } ? new VarValue(d.UtcDateTime.ToString("yyyy-MM-dd", Inv), d.UtcDateTime.ToString("d MMMM yyyy", Inv)) : null),
        V("spansh.known", "EDSM & Spansh", "Spansh has the system", "yes", c => c.Facts.Spansh is { } s ? VarValue.YesNo(s.Known) : null),
        V("spansh.bodies", "EDSM & Spansh", "Bodies on Spansh", "5", c => c.Facts.Spansh is { } s ? VarValue.Count(s.Known ? s.BodyCount ?? 0 : 0) : null),
        V("spansh.updated", "EDSM & Spansh", "Spansh last got data (date)", "2026-11-02",
            c => c.Facts.Spansh is { Updated: { } d } ? new VarValue(d.UtcDateTime.ToString("yyyy-MM-dd", Inv), d.UtcDateTime.ToString("d MMMM yyyy", Inv)) : null),
        V("lookup.most", "EDSM & Spansh", "Most bodies anyone knows (honk, EDSM, Spansh)", "14",
            c => Most(c) is { } n ? VarValue.Count(n) : null),
        V("lookup.edsmmissing", "EDSM & Spansh", "Bodies EDSM is missing", "2",
            c => BodyKnowledge.EdsmMissing(c.Facts.Edsm, Most(c)) is { } n ? VarValue.Count(n) : null),
        V("lookup.spanshmissing", "EDSM & Spansh", "Bodies Spansh is missing", "0",
            c => BodyKnowledge.SpanshMissing(c.Facts.Spansh, Most(c)) is { } n ? VarValue.Count(n) : null),
        V("lookup.spanshmore", "EDSM & Spansh", "Spansh knows more bodies than EDSM", "yes",
            c => c.Facts.Edsm is not null && c.Facts.Spansh is not null ? VarValue.YesNo(BodyKnowledge.SpanshKnowsMore(c.Facts.Edsm, c.Facts.Spansh)) : null),

        // ---- The clock ----
        V("time.local", "Time", "Your time", "21:14", c => VarValue.Of(DateTimeOffset.Now.ToString("HH:mm", Inv))),
        V("time.game", "Time", "Game time (UTC)", "20:14", c => VarValue.Of(c.Time.UtcDateTime.ToString("HH:mm", Inv))),
        V("time.date", "Time", "Game date", "3312-11-25", c => VarValue.Of(c.Time.UtcDateTime.AddYears(1286).ToString("yyyy-MM-dd", Inv))),
    ];

    private static double Sq(double v) => v * v;

    private static int? Most(AlertContext c) =>
        BodyKnowledge.MostBodies(c.System?.BodyCount, c.System?.ScannedCount ?? 0, c.Facts.Edsm, c.Facts.Spansh);

    public static AlertVariable? Find(string key) => All.FirstOrDefault(v => v.Key == key);

    /// <summary>The value of <paramref name="v"/> for an event; null when it is not known.</summary>
    public static VarValue? Read(CustomVar v, AlertContext c)
    {
        if (Find(v.Key) is not { } def) return null;
        try
        {
            if (v.Key == EventField && v.Decimals is { } decimals && c.Field(v.Field) is { ValueKind: JsonValueKind.Number } n)
                return Number(n.GetDouble(), decimals, n.GetRawText());
            return def.Read(c, v.Field);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or KeyNotFoundException or ArgumentException) { return null; }
    }

    /// <summary>A number with <paramref name="decimals"/> decimals (<see cref="CustomVar.AllDecimals"/>: all it has).</summary>
    internal static VarValue Number(double d, int decimals, string raw)
    {
        var places = decimals == CustomVar.AllDecimals ? new string('#', 15) : new string('0', decimals);
        var dot = places.Length > 0 ? "." + places : "";
        return new VarValue(d.ToString("#,0" + dot, Inv), d.ToString("0" + dot, Inv), d) { Raw = raw };
    }

    private static VarValue? FieldValue(AlertContext c, string field, bool credits)
    {
        if (c.Field(field) is not { } e) return null;
        switch (e.ValueKind)
        {
            case JsonValueKind.Number:
                var d = e.GetDouble();
                if (credits) return VarValue.Credits((long)Math.Round(d));
                var whole = Math.Abs(d - Math.Round(d)) < 1e-9;
                var text = whole ? d.ToString("#,0", Inv) : d.ToString("#,0.##", Inv);
                return new VarValue(text, whole ? d.ToString("0", Inv) : d.ToString("0.##", Inv), d) { Raw = e.GetRawText() };
            case JsonValueKind.True: return VarValue.YesNo(true);
            case JsonValueKind.False: return VarValue.YesNo(false);
            case JsonValueKind.String:
                var s = e.GetString() ?? "";
                // "$SAA_SignalType_Biological;" and the like: the readable middle.
                if (s.StartsWith('$') && s.EndsWith(';')) s = Regex.Replace(s.Trim('$', ';'), "^.*?_", "").Replace('_', ' ');
                return new VarValue(s, s, ParseNumberOrNull(s)) { Raw = e.GetString() ?? "" };
            case JsonValueKind.Array:
                var items = e.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Object
                    ? (x.TryGetProperty("Type_Localised", out var tl) ? tl.GetString() : x.TryGetProperty("Name_Localised", out var nl) ? nl.GetString()
                        : x.TryGetProperty("Name", out var n) ? n.ToString() : x.TryGetProperty("Type", out var ty) ? ty.ToString() : null)
                    : x.ToString()).Where(x => x is { Length: > 0 }).ToList();
                return items.Count > 0 ? new VarValue(string.Join(", ", items!), string.Join(", ", items!), e.GetArrayLength()) : VarValue.Count(e.GetArrayLength());
            default: return null;
        }
    }

    private static double? ParseNumberOrNull(string s) =>
        double.TryParse(s, NumberStyles.Float, Inv, out var d) ? d : null;
}

/// <summary>The words and numbers of an own alert: events typed in When, the {n} in a line, filling them in.</summary>
public static partial class CustomTemplate
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [GeneratedRegex(@"\{\s*(\d{1,2})\s*\}")]
    private static partial Regex SlotRegex();

    /// <summary>The longest line that is kept (a toast's line, a few sentences spoken).</summary>
    public const int MaxLine = 240;

    /// <summary>Marks that could be read as markup or a template by something downstream (a voice, a view).</summary>
    private const string Dropped = "<>\\`";

    /// <summary>
    /// A typed line made safe to show and speak: what could inject something goes (markup brackets &lt; &gt;,
    /// backslashes and backticks, braces that are not a {n} slot, control characters, invisible formatting and
    /// direction marks, broken surrogates); other special characters stay. Line breaks become spaces, spaces are
    /// collapsed, the line is cut at <see cref="MaxLine"/> and ends with a full stop when it has no . ! or ? at the
    /// end. An empty line stays empty.
    /// </summary>
    public static string Sanitize(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return "";
        var sb = new StringBuilder(line.Length);
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '{' && SlotRegex().Match(line, i) is { Success: true } m && m.Index == i)
            {
                sb.Append('{').Append(m.Groups[1].Value).Append('}');
                i += m.Length - 1;
            }
            else if (char.IsWhiteSpace(ch) || char.IsControl(ch)) sb.Append(' ');
            else if (char.IsHighSurrogate(ch) && i + 1 < line.Length && char.IsLowSurrogate(line[i + 1])) sb.Append(ch).Append(line[++i]);
            else if (char.IsSurrogate(ch) || ch is '{' or '}' || Dropped.Contains(ch)
                     || char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.Format) continue;
            else sb.Append(ch);
        }
        var text = CollapseSpaces(sb.ToString()).Trim();
        if (text.Length > MaxLine)
        {
            var cut = text.LastIndexOf(' ', MaxLine);
            text = text[..(cut > MaxLine / 2 ? cut : MaxLine)].TrimEnd(',', ';', ':', '-', '–', ' ');
        }
        // A slot cut in half at the end is dropped.
        if (text.LastIndexOf('{') is var open and >= 0 && text.IndexOf('}', open) < 0) text = text[..open].TrimEnd();
        if (text.Length == 0) return "";
        if (!".!?".Contains(text[^1])) text = text.TrimEnd(',', ';', ':', '-', '–') + ".";
        return text;
    }

    [GeneratedRegex(@"[A-Za-z][A-Za-z0-9_]*")]
    private static partial Regex EventRegex();

    /// <summary>"{SAAScanComplete} {Scan}", "Scan, FSDJump" → the event names.</summary>
    public static IReadOnlyList<string> Events(string? when) =>
        when is null ? [] : [.. EventRegex().Matches(when).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>How many values the lines need: the highest {n} in them (0 for none).</summary>
    public static int Slots(params string?[] lines) =>
        lines.Where(l => l is not null).SelectMany(l => SlotRegex().Matches(l!)).Select(m => int.Parse(m.Groups[1].Value, Inv))
            .DefaultIfEmpty(0).Max();

    /// <summary>The line with {n} filled in: the toast's text, or (spoken) the voice's words. Unknown values say "unknown".</summary>
    public static string Fill(string line, IReadOnlyList<VarValue?> values, bool spoken)
    {
        var text = SlotRegex().Replace(line, m =>
        {
            var n = int.Parse(m.Groups[1].Value, Inv) - 1;
            if (n < 0 || n >= values.Count || values[n] is not { } v) return spoken ? "unknown" : "?";
            return spoken ? v.Spoken : v.Text;
        });
        return CollapseSpaces(text).Trim();
    }

    private static string CollapseSpaces(string s)
    {
        var sb = new StringBuilder(s.Length);
        var space = false;
        foreach (var ch in s)
        {
            if (ch == ' ')
            {
                if (!space) sb.Append(ch);
                space = true;
            }
            else
            {
                sb.Append(ch);
                space = false;
            }
        }
        return sb.ToString();
    }

    /// <summary>"1.2M", "800k", "2,500", "3B" → a number; null when it is not one.</summary>
    public static double? ParseNumber(string? text)
    {
        var t = (text ?? "").Trim().Replace(",", "").Replace(" ", "").Replace("CR", "", StringComparison.OrdinalIgnoreCase)
            .Replace("cr", "", StringComparison.OrdinalIgnoreCase);
        if (t.Length == 0) return null;
        var mult = char.ToLowerInvariant(t[^1]) switch { 'k' => 1e3, 'm' => 1e6, 'b' => 1e9, _ => 1.0 };
        if (mult != 1.0) t = t[..^1];
        return double.TryParse(t, NumberStyles.Float, Inv, out var v) ? v * mult : null;
    }

    /// <summary>
    /// The alert for <paramref name="def"/> when <paramref name="c"/> comes, or null when the event is not one of its
    /// events or its condition does not hold.
    /// </summary>
    public static Alert? Evaluate(CustomAlertDef def, AlertContext c)
    {
        if (!def.Events.Contains(c.Event, StringComparer.OrdinalIgnoreCase)) return null;
        if (!ConditionsHold(def, c)) return null;
        return Make(def, c);
    }

    /// <summary>
    /// Whether the conditions of <paramref name="def"/> hold for <paramref name="c"/>: no conditions always hold;
    /// otherwise any group (conditions joined by "and", groups split at "or") whose conditions all hold is enough.
    /// </summary>
    public static bool ConditionsHold(CustomAlertDef def, AlertContext c)
    {
        if (def.Conditions.Count == 0) return true;
        var group = true;
        for (var i = 0; i < def.Conditions.Count; i++)
        {
            var cond = def.Conditions[i];
            if (i > 0 && cond.Join == ConditionJoin.Or)
            {
                if (group) return true;
                group = true;
            }
            group &= cond.Holds(AlertVariables.Read(cond.Var, c), cond.Other is { } o ? AlertVariables.Read(o, c) : null);
        }
        return group;
    }

    /// <summary>The alert with its values filled in from <paramref name="c"/>, whatever the event (the preview).</summary>
    public static Alert Make(CustomAlertDef def, AlertContext c)
    {
        var slots = Slots(def.Text, def.Speech);
        var values = new List<VarValue?>();
        for (var i = 0; i < slots; i++) values.Add(i < def.Vars.Count ? AlertVariables.Read(def.Vars[i], c) : null);
        var text = Fill(def.Text, values, spoken: false);
        var speech = Fill(def.Speech.Trim().Length > 0 ? def.Speech : def.Text, values, spoken: true);
        var kind = def.Kind;
        return new Alert(kind, kind.Title, text, speech, def.Tone, null, c.Time);
    }
}
