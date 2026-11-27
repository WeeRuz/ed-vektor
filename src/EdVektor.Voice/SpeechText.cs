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

    /// <summary>The line with lone body and star letters spelled as they are said.</summary>
    public static string ForKitten(string text)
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
}
