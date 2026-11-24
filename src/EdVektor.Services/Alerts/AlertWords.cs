using System.Globalization;
using EdVektor.Journal;

namespace EdVektor.Services.Alerts;

/// <summary>How alerts write and say things: credits, body names, planet and star types.</summary>
public static class AlertWords
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>"2.4M CR", "850k CR" (the toast).</summary>
    public static string Credits(long value)
    {
        var a = Math.Abs((double)value);
        var (div, suffix) = a switch
        {
            >= 1e9 => (1e9, "B"),
            >= 1e6 => (1e6, "M"),
            >= 1e3 => (1e3, "k"),
            _ => (1.0, ""),
        };
        var v = value / div;
        var fmt = Math.Abs(v) >= 100 ? "0" : Math.Abs(v) >= 10 ? "0.#" : "0.#";
        return v.ToString(fmt, Inv) + suffix + " CR";
    }

    /// <summary>"2.4 million", "850 thousand", "1.2 billion", "500 credits" (the voice).</summary>
    public static string Spoken(long value)
    {
        var a = Math.Abs((double)value);
        if (a >= 1e9) return Round(value / 1e9) + " billion";
        if (a >= 1e6) return Round(value / 1e6) + " million";
        if (a >= 1e3) return Math.Round(value / 1e3).ToString("0", Inv) + " thousand";
        return value.ToString(Inv) + " credits";
    }

    private static string Round(double v) => v.ToString(Math.Abs(v) >= 10 ? "0" : "0.#", Inv);

    /// <summary>The body's name without the system's: "A 3" for "Synuefe AB-C d1-2 A 3"; "the main star" for the system's own name.</summary>
    public static string BodyShort(string body, string system)
    {
        if (body.Equals(system, StringComparison.OrdinalIgnoreCase)) return "the main star";
        return body.StartsWith(system + " ", StringComparison.OrdinalIgnoreCase) ? body[(system.Length + 1)..] : body;
    }

    /// <summary>"Earth-like world", "Terraformable water world", "Class 2 gas giant", "Neutron star"...</summary>
    public static string BodyType(ScannedBody b)
    {
        if (b.IsStar) return StarName(b.StarType);
        var type = PlanetType(b.PlanetClass);
        if (b.Terraformable && type.Length > 0) type = "Terraformable " + char.ToLowerInvariant(type[0]) + type[1..];
        return type.Length > 0 ? type : "Body";
    }

    /// <summary>The planet class as people say it.</summary>
    public static string PlanetType(string? c) => c switch
    {
        null => "",
        "Earthlike body" => "Earth-like world",
        "High metal content body" => "High metal content world",
        "Metal rich body" => "Metal-rich body",
        "Helium rich gas giant" => "Helium-rich gas giant",
        "Gas giant with water based life" => "Gas giant with water-based life",
        "Gas giant with ammonia based life" => "Gas giant with ammonia-based life",
        _ when c.StartsWith("Sudarsky class ", StringComparison.Ordinal) => "Class " + Roman(c["Sudarsky class ".Length..].Replace(" gas giant", "")) + " gas giant",
        _ => c,
    };

    private static string Roman(string r) => r switch { "I" => "1", "II" => "2", "III" => "3", "IV" => "4", "V" => "5", _ => r };

    /// <summary>The star class as people say it: "Neutron star", "White dwarf", "Black hole", "M red dwarf", "K star".</summary>
    public static string StarName(string? c) => c switch
    {
        null or "" => "Unknown star",
        "N" => "Neutron star",
        "H" => "Black hole",
        "SupermassiveBlackHole" => "Supermassive black hole",
        "TTS" => "T Tauri star",
        "AeBe" => "Herbig Ae/Be star",
        "M" => "M red dwarf",
        "L" or "T" or "Y" => c + " brown dwarf",
        "MS" or "S" => c + " type giant",
        "X" => "Exotic star",
        _ when c[0] == 'D' => "White dwarf",
        _ when c[0] == 'W' => "Wolf-Rayet star",
        _ when c[0] == 'C' => "Carbon star",
        _ when c.EndsWith("_RedGiant", StringComparison.Ordinal) => c[..1] + " red giant",
        _ when c.EndsWith("_RedSuperGiant", StringComparison.Ordinal) => c[..1] + " red supergiant",
        _ when c.EndsWith("_BlueWhiteSuperGiant", StringComparison.Ordinal) => c[..1] + " blue-white supergiant",
        _ when c.EndsWith("_BlueWhiteGiant", StringComparison.Ordinal) => c[..1] + " blue-white giant",
        _ when c.Contains('_') => c[..c.IndexOf('_')] + " giant",
        _ => c + " star",
    };

    /// <summary>A neutron star, a white dwarf or a black hole: the stars a route warns about.</summary>
    public static bool IsSpecial(string? c) => c is "N" or "H" or "SupermassiveBlackHole" || c is { Length: > 0 } && c[0] == 'D';

    /// <summary>"a" or "an" before a word.</summary>
    public static string A(string word) => word.Length > 0 && "AEIOUaeiou".Contains(word[0]) ? "an " + word : "a " + word;
}
