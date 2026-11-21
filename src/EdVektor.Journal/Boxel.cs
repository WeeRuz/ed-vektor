using System.Globalization;
using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>
/// A boxel: a cube of space whose systems share one procedural name. <c>Dryeia Prao DB-U d4</c> is sector
/// <c>Dryeia Prao</c>, letters <c>DB-U</c>, mass code <c>d</c> (a to h, the main star's mass) and number <c>4</c>;
/// its systems are <c>Dryeia Prao DB-U d4-0</c>, <c>-1</c> and so on. When the number is 0 the game leaves it and the
/// dash out: the systems of boxel <c>Eord Ploe BW-C d</c> are <c>Eord Ploe BW-C d0</c>, <c>d1</c> … <c>d769</c>.
/// Systems with proper names (Sol) are in no boxel.
/// </summary>
/// <param name="Number">The boxel's number after the mass code; empty for 0.</param>
public sealed record BoxelName(string Sector, string Letters, char Mass, string Number)
{
    /// <summary>"Dryeia Prao DB-U d4" ("Eord Ploe BW-C d" for number 0).</summary>
    public string Label => $"{Sector} {Letters} {Mass}{Number}";

    /// <summary>Number 0: its system names have no dash ("… d769"), and a name search for it also finds the other numbers.</summary>
    public bool IsZero => Number.Length == 0;

    /// <summary>What every system name in the boxel starts with: "Dryeia Prao DB-U d4-" ("Eord Ploe BW-C d" for number 0).</summary>
    public string Prefix => IsZero ? Label : Label + "-";

    /// <summary>Lower case, to use as a key.</summary>
    public string Key => Label.ToLowerInvariant();

    public string SystemName(int index) => Prefix + index.ToString(CultureInfo.InvariantCulture);

    public override string ToString() => Label;

    /// <summary>The game does not care about case: "dryeia prao db-u D4" is the same boxel.</summary>
    public bool Equals(BoxelName? other) => other is not null && Key == other.Key;

    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);

    /// <summary>
    /// Reads a boxel name as people write it ("Dryeia Prao DB-U d4"), or a system name with a dash ("… d4-18"), into
    /// the boxel; null when it is neither. A name without a dash is taken as a boxel: use <see cref="Split"/> for a
    /// system name, where "… d17" is system 17 of boxel "… d".
    /// </summary>
    public static BoxelName? Parse(string? input) => Read(input) is { } r ? r.Boxel : null;

    /// <summary>The boxel and number of a system name: "… d4-18" is 18 in "… d4", "… d769" is 769 in "… d".</summary>
    public static (BoxelName Boxel, int Index)? Split(string? system)
    {
        if (Read(system) is not { } r) return null;
        if (r.Index is { } i) return (r.Boxel, i);
        // No dash: the digits are the system's number in boxel 0.
        if (r.Dash || r.Boxel.IsZero || !int.TryParse(r.Boxel.Number, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return null;
        return (r.Boxel with { Number = "" }, n);
    }

    private static (BoxelName Boxel, int? Index, bool Dash)? Read(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var tokens = input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 3) return null;
        var last = tokens[^1];
        var dash = last.IndexOf('-');
        var head = last;
        int? index = null;
        if (dash >= 0)
        {
            var tail = last[(dash + 1)..];
            if (!tail.All(char.IsAsciiDigit)) return null;
            if (tail.Length > 0)
            {
                if (!int.TryParse(tail, NumberStyles.None, CultureInfo.InvariantCulture, out var i)) return null;
                index = i;
            }
            head = last[..dash];
        }
        if (head.Length == 0) return null;
        var mass = char.ToLowerInvariant(head[0]);
        if (mass is < 'a' or > 'h') return null;
        var number = head[1..];
        if (!number.All(char.IsAsciiDigit)) return null;
        number = number.TrimStart('0');
        var letters = tokens[^2];
        if (letters.Length != 4 || !char.IsAsciiLetter(letters[0]) || !char.IsAsciiLetter(letters[1]) || letters[2] != '-' || !char.IsAsciiLetter(letters[3]))
            return null;
        return (new BoxelName(string.Join(' ', tokens[..^2]), letters.ToUpperInvariant(), mass, number), index, dash >= 0);
    }

    /// <summary>The number of <paramref name="system"/> in this boxel, or null when it is not one of its systems.</summary>
    public int? IndexOf(string? system) =>
        Split(system) is { } s && s.Boxel.Equals(this) ? s.Index : null;
}

/// <summary>
/// Which systems the game has shown to exist, per boxel: every system jumped to, set as target (FSDTarget) or on a
/// plotted route. The names are procedural, so when <c>… d4-40</c> exists every lower number exists too: the highest
/// number seen says the boxel holds at least that many systems plus one.
/// </summary>
/// <remarks>Not thread safe: feed it from one thread.</remarks>
public sealed class BoxelProofs
{
    private readonly Dictionary<string, int> _highest = new(StringComparer.Ordinal);

    /// <summary>The events that name a system that exists.</summary>
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal) { "FSDTarget", "FSDJump", "Location", "CarrierJump" };

    /// <summary>Boxel key (lower case) → the highest number seen.</summary>
    public IReadOnlyDictionary<string, int> Highest => _highest;

    /// <summary>The highest number seen in <paramref name="boxel"/>, or null.</summary>
    public int? HighestIn(BoxelName boxel) => _highest.TryGetValue(boxel.Key, out var i) ? i : null;

    /// <summary>Takes in one journal event; true when a boxel grew.</summary>
    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement data)
    {
        var field = eventName == "FSDTarget" ? "Name" : "StarSystem";
        return Events.Contains(eventName) && data.TryGetProperty(field, out var n) && n.ValueKind == JsonValueKind.String && Add(n.GetString());
    }

    /// <summary>A system the game shows exists; true when its boxel grew.</summary>
    public bool Add(string? system)
    {
        return BoxelName.Split(system) is { } s && Raise(s.Boxel.Key, s.Index);
    }

    /// <summary>Raises the highest number of a boxel (from what was saved earlier); true when it grew.</summary>
    public bool Raise(string key, int index)
    {
        if (_highest.TryGetValue(key, out var had) && had >= index) return false;
        _highest[key] = index;
        return true;
    }
}
