using System.Text;
using System.Text.RegularExpressions;

namespace EdVektor.Voice;

/// <summary>
/// Makes a line easier for KittenTTS to say. Its pronunciation (espeak-ng) reads a lone letter as a word: "A 3" came
/// out with a short "a" as in "a planet" (WeeRuz 2026-11-24). Body and star letters are spelled out the way they are
/// said ("Colonia A 3" -> "Colonia eh 3", "B 2 a" -> "bee 2 eh"), so they sound like letters.
/// The parts of generated system names are spelled too: "Dryeia Prao SP-A b20-0" -> "Dryeia Prao ess pee eh bee 20
/// dash 0" (KittenTTS said "spa" and "b20-oh", WeeRuz 2026-11-24).
/// <para>The spellings are checked against espeak-ng's phonemes: "ay" is read as "eye", "eff" is spelled out.</para>
/// <para>
/// Numbers are written out as words, with their units ("998 k" -> "nine hundred and ninety-eight k", "2.4M CR" -> "two
/// point four million credits", "12.5 Ls" -> "twelve point five light seconds"): KittenTTS got numbers wrong
/// (WeeRuz 2026-12-04), and the model was trained on text with numbers written out. "k" stays "k" (WeeRuz).
/// </para>
/// </summary>
public static partial class SpeechText
{
    private static readonly string[] Letters =
    [
        "eh", "bee", "see", "dee", "ee", "ef", "jee", "aitch", "eye", "jay", "kay", "ell", "em",
        "en", "oh", "pee", "cue", "ar", "ess", "tee", "you", "vee", "double you", "ex", "why", "zee",
    ];

    /// <summary>A word with whatever punctuation is around it.</summary>
    [GeneratedRegex(@"^(?<pre>[(""']*)(?<word>[A-Za-z0-9-]+)(?<post>[)""'.,!?;:]*)$")]
    private static partial Regex Token();

    /// <summary>The letters of a generated name: "SP-A", "AB-C".</summary>
    [GeneratedRegex(@"^[A-Z]{1,3}-[A-Z]$")]
    private static partial Regex SectorLetters();

    /// <summary>The mass code and number of a generated name: "b20-0", "d3-94", "a1".</summary>
    [GeneratedRegex(@"^(?<letter>[a-hA-H])(?<n>\d+)(?:-(?<m>\d+))?$")]
    private static partial Regex MassCode();

    /// <summary>The line as KittenTTS should get it: letters in names spelled, numbers and units in words.</summary>
    public static string ForKitten(string text) => Numbers(Letters_(Kelvin().Replace(text, " kelvin")));

    /// <summary>"1,006 K" is a temperature: said "kelvin", not spelled as the letter (WeeRuz 2026-12-04).</summary>
    [GeneratedRegex(@"(?<=\d)\s?K(?![\w])")]
    private static partial Regex Kelvin();

    /// <summary>The line with lone body and star letters spelled as they are said.</summary>
    internal static string Letters_(string text)
    {
        var parts = text.Split(' ');
        var words = parts.Select(p => Token().Match(p) is { Success: true } m ? m.Groups["word"].Value : null).ToArray();
        var sb = new StringBuilder(text.Length + 16);
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            var word = words[i];
            if (word is not null && Spelled(word) is { } spelled)
            {
                var m = Token().Match(parts[i]);
                sb.Append(m.Groups["pre"].Value).Append(spelled).Append(m.Groups["post"].Value);
            }
            else if (word is not null && IsDesignation(word, i > 0 ? words[i - 1] : null, i + 1 < parts.Length ? words[i + 1] : null,
                    i == 0 || parts[i - 1].EndsWith('.') || parts[i - 1].EndsWith('!') || parts[i - 1].EndsWith('?')))
            {
                var m = Token().Match(parts[i]);
                sb.Append(m.Groups["pre"].Value)
                  .Append(string.Join(' ', word.Select(c => Letters[char.ToUpperInvariant(c) - 'A'])))
                  .Append(m.Groups["post"].Value);
            }
            else sb.Append(parts[i]);
        }
        return sb.ToString();
    }

    private static string Spell(string letters) =>
        string.Join(' ', letters.Where(char.IsAsciiLetter).Select(c => Letters[char.ToUpperInvariant(c) - 'A']));

    /// <summary>A part of a generated name, spelled; null for anything else.</summary>
    private static string? Spelled(string word)
    {
        if (SectorLetters().IsMatch(word)) return Spell(word);
        if (MassCode().Match(word) is { Success: true } m)
            return $"{Spell(m.Groups["letter"].Value)} {m.Groups["n"].Value}" + (m.Groups["m"].Success ? $" dash {m.Groups["m"].Value}" : "");
        return null;
    }

    /// <summary>
    /// A star or body letter: a capital letter on its own ("A", but "I" only next to a number, so "I am" stays), a
    /// pair or more of star letters A-H next to a number or another letter ("AB 1", "Sol ABC"), or a small letter
    /// right after a number ("3 a", a moon) — never the word "a" (or "A" starting a sentence).
    /// </summary>
    private static bool IsDesignation(string word, string? before, string? after, bool sentenceStart)
    {
        static bool IsNumber(string? w) => w is { Length: > 0 } && w.All(char.IsAsciiDigit);
        if (!word.All(char.IsAsciiLetter)) return false;
        var nextToNumber = IsNumber(before) || IsNumber(after);
        if (word.Length == 1)
        {
            var c = word[0];
            if (char.IsAsciiLetterLower(c)) return IsNumber(before);
            // "A planet" at the start of a sentence is the word "a".
            if (c == 'A' && sentenceStart && after is { Length: > 0 } && char.IsAsciiLetterLower(after[0])) return false;
            return c != 'I' || nextToNumber;
        }
        return word.Length <= 4 && word.All(c => c is >= 'A' and <= 'H') && (nextToNumber || after is null);
    }

    // ---- Numbers ----

    /// <summary>
    /// A number: an optional sign or "x" (times), digits with optional thousands commas, an optional decimal part, and
    /// an optional suffix or unit. Not inside a word ("d3" in a system name is spelled before this runs).
    /// </summary>
    [GeneratedRegex(@"(?<![\w.,])(?<times>[x×]\s?)?(?<sign>[-−](?=\d))?(?<int>\d{1,3}(?:,\d{3})+|\d+)(?:\.(?<frac>\d+))?" +
                    @"(?:(?<ord>st|nd|rd|th)\b|(?<big>[MB](?=\s|$|[.,!?;:)]))?(?:\s?(?<unit>%|Ls|ls|LS|ly|LY|Ly|CR|Cr|cr|AU|au|km|kg|ton|tons|t|g)(?![\w]))?)(?![\w])")]
    private static partial Regex Number();

    /// <summary>The line with every number written out in words.</summary>
    internal static string Numbers(string text) => Number().Replace(text, m =>
    {
        var sb = new StringBuilder();
        if (m.Groups["times"].Success) sb.Append("times ");
        if (m.Groups["sign"].Success) sb.Append("minus ");
        var digits = m.Groups["int"].Value.Replace(",", "");
        if (!long.TryParse(digits, out var n) || digits.Length > 15) return m.Value; // far too big to say as a number
        var ordinal = m.Groups["ord"].Success;
        var words = ordinal ? Ordinal(n) : Words(n);
        sb.Append(words);
        var one = n == 1 && !m.Groups["frac"].Success;
        if (m.Groups["frac"].Success)
            // A comma before "point" after hundred/thousand/million: KittenTTS dropped the end of the word before the
            // "p" and said "four hunrd point five" (WeeRuz 2026-12-12, "400.5 ly"). Commas between the digits:
            // KittenTTS ran "zero four six" together (WeeRuz 2026-12-05, "0.046 g").
            sb.Append(EndsInScale(words) ? ", point " : " point ").Append(string.Join(", ", m.Groups["frac"].Value.Select(c => Small[c - '0'])));
        if (m.Groups["big"].Success) sb.Append(m.Groups["big"].Value == "M" ? " million" : " billion");
        if (m.Groups["unit"].Success)
        {
            var unit = m.Groups["unit"].Value;
            sb.Append(unit is "g" ? ", " : " ").Append(unit switch
            {
                "%" => "percent",
                "Ls" or "ls" or "LS" => one ? "light second" : "light seconds",
                "ly" or "LY" or "Ly" => one ? "light year" : "light years",
                "CR" or "Cr" or "cr" => one ? "credit" : "credits",
                "AU" or "au" => "A U",
                "km" => one ? "kilometre" : "kilometres",
                "kg" => one ? "kilogram" : "kilograms",
                "t" or "ton" or "tons" => one ? "ton" : "tons",
                "g" => "gee", // after a comma: "six gee" came out as "sixty"
                _ => unit,
            });
        }
        return sb.ToString();
    });

    /// <summary>Whether the spoken number ends in "hundred", "thousand", "million", "billion" or "trillion".</summary>
    private static bool EndsInScale(string words) =>
        words.EndsWith(" hundred", StringComparison.Ordinal) || Scales.Any(s => words.EndsWith(" " + s.Name, StringComparison.Ordinal));

    private static readonly string[] Small =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
        "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    ];

    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    private static readonly (long Size, string Name)[] Scales =
        [(1_000_000_000_000, "trillion"), (1_000_000_000, "billion"), (1_000_000, "million"), (1_000, "thousand")];

    /// <summary>"one thousand and six", "six thousand, three hundred and fifty-three": British "and", a comma after a thousand (WeeRuz 2026-12-04/05).</summary>
    public static string Words(long n)
    {
        if (n < 0) return "minus " + Words(-n);
        if (n < 20) return Small[n];
        var parts = new List<string>();
        var scales = 0;
        foreach (var (size, name) in Scales)
        {
            if (n < size) continue;
            parts.Add(Words(n / size) + " " + name);
            scales++;
            n %= size;
        }
        if (n >= 100) { parts.Add(Small[n / 100] + " hundred"); n %= 100; }
        // British "and": without it KittenTTS swallowed "hundred" (WeeRuz 2026-12-05; all 8 voices checked).
        if (n > 0) parts.Add((parts.Count > 0 ? "and " : "") + (n < 20 ? Small[n] : Tens[n / 10] + (n % 10 > 0 ? "-" + Small[n % 10] : "")));
        // A comma after "thousand"/"million": without it KittenTTS swallowed "thousand" and said "six thousand three
        // hundred" as "sixty-three hundred" (WeeRuz 2026-12-05, heard again with speech recognition).
        var sb = new StringBuilder(parts[0]);
        for (var i = 1; i < parts.Count; i++)
            sb.Append(i <= scales && !parts[i].StartsWith("and ", StringComparison.Ordinal) ? ", " : " ").Append(parts[i]);
        return sb.ToString();
    }

    /// <summary>"first", "twenty-second", "one hundredth".</summary>
    public static string Ordinal(long n)
    {
        var w = Words(n);
        var cut = Math.Max(w.LastIndexOf(' '), w.LastIndexOf('-')) + 1;
        var last = w[cut..];
        var ord = last switch
        {
            "one" => "first", "two" => "second", "three" => "third", "five" => "fifth", "eight" => "eighth",
            "nine" => "ninth", "twelve" => "twelfth",
            _ when last.EndsWith('y') => last[..^1] + "ieth",
            _ => last + "th",
        };
        return w[..cut] + ord;
    }
}
