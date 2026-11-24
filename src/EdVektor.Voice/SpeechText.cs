using System.Text;
using System.Text.RegularExpressions;

namespace EdVektor.Voice;

/// <summary>
/// Makes a line easier for KittenTTS to say. Its pronunciation (espeak-ng) reads a lone letter as a word: "A 3" came
/// out with a short "a" as in "a planet" (WeeRuz 2026-11-24). Body and star letters are spelled out the way they are
/// said ("Colonia A 3" -> "Colonia eh 3", "B 2 a" -> "bee 2 eh"), so they sound like letters.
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
    [GeneratedRegex(@"^(?<pre>[(""']*)(?<word>[A-Za-z0-9]+)(?<post>[)""'.,!?;:]*)$")]
    private static partial Regex Token();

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
            if (word is not null && IsDesignation(word, i > 0 ? words[i - 1] : null, i + 1 < parts.Length ? words[i + 1] : null))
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

    /// <summary>
    /// A star or body letter: a capital letter on its own ("A", but "I" only next to a number, so "I am" stays), a
    /// pair or more of star letters A-H next to a number or another letter ("AB 1", "Sol ABC"), or a small letter
    /// right after a number ("3 a", a moon) — never the word "a" in a sentence.
    /// </summary>
    private static bool IsDesignation(string word, string? before, string? after)
    {
        static bool IsNumber(string? w) => w is { Length: > 0 } && w.All(char.IsAsciiDigit);
        if (!word.All(char.IsAsciiLetter)) return false;
        var nextToNumber = IsNumber(before) || IsNumber(after);
        if (word.Length == 1)
        {
            var c = word[0];
            if (char.IsAsciiLetterLower(c)) return IsNumber(before);
            return c != 'I' || nextToNumber;
        }
        return word.Length <= 4 && word.All(c => c is >= 'A' and <= 'H') && (nextToNumber || after is null);
    }
}
