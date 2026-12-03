// =====================================================================================================================
//  EXOBIOLOGY PREDICTION: PORTED FROM EDEXO BY BAHUCKEL (by way of Elite Nexus's port)
//  EDEXO: https://github.com/bahuckel/EDEXO
//
//  Required Notice: Copyright (c) 2026 bahuckel (https://bahuckel.com/projects/edexo-compare)
//
//  Code: PolyForm Noncommercial License 1.0.0 with EDEXO's additional permissions (licenses/EDEXO-LICENSE.txt).
//  Data (edexo-db.json): CC BY-NC-SA 3.0, partly derived from EDAstro (CMDR Orvidius) (licenses/EDEXO-DATA-LICENSE.txt);
//  region map MIT (c) 2020 Ben Peddell. Non-commercial use only. See THIRD-PARTY-NOTICES.md.
//  Used in ED Vektor with permission granted by bahuckel on 2026-11-30.
// =====================================================================================================================

using System.Text;

namespace EdVektor.Journal.Exo;

/// <summary>String normalisation shared by the matcher and the ranking, so the journal's and the corpus's spellings bucket alike.</summary>
public static class ExoText
{
    private static bool AsciiAlnum(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';
    private static bool AsciiAlpha(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    /// <summary>Lower-case letters and digits only.</summary>
    public static string Squash(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) if (AsciiAlnum(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>Lower-case letters only.</summary>
    public static string Letters(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) if (AsciiAlpha(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    public static string FoldSpellingLower(string s) => s.ToLowerInvariant().Replace("sulfur", "sulphur");

    private static List<string> Words(string s) =>
        [.. SplitNonAlnum(s.ToLowerInvariant())];

    private static IEnumerable<string> SplitNonAlnum(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            if (AsciiAlnum(c)) sb.Append(c);
            else if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    private static bool StartsWithWs(string s) => s.Length > 0 && char.IsWhiteSpace(s[0]);

    /// <summary>Drops leading "hot", "thin" and "thick" words.</summary>
    public static string StripAtmosphereDensity(string text)
    {
        var t = text.Trim();
        while (true)
        {
            var lower = t.ToLowerInvariant();
            int? cut = null;
            foreach (var w in new[] { "hot", "thin", "thick" })
                if (lower.StartsWith(w, StringComparison.Ordinal) && StartsWithWs(lower[w.Length..])) { cut = w.Length; break; }
            if (cut is { } n) t = t[n..].TrimStart();
            else return t.Trim();
        }
    }

    public static bool IsNoAtmosphereText(string text)
    {
        var lo = text.Trim().ToLowerInvariant().Replace('_', ' ');
        return lo == "none" || lo.Contains("no atmosphere");
    }

    /// <summary>"CarbonDioxide", "Carbon dioxide", "NeonRich" → "carbondioxide", "neon".</summary>
    public static string AtmosphereCompositionKey(string token)
    {
        var t = Squash(FoldSpellingLower(token.Trim()));
        return t.EndsWith("rich", StringComparison.Ordinal) ? t[..^4] : t;
    }

    public static string AtmosphereTypeKey(string s) => Letters(s);

    public static bool IsCodexAnyThinAtmospherePhrase(string s)
    {
        var w = Words(s);
        if (!w.Contains("thin") || !w.Contains("atmosphere")) return false;
        return w.Contains("any") || w.Contains("required") || w.Contains("all");
    }

    public static bool AllowlistMeansAnyThin(IReadOnlyList<string> allowed) =>
        allowed.Count > 0 && allowed.All(a =>
        {
            var raw = a.Trim();
            return raw.Length > 0 && (IsCodexAnyThinAtmospherePhrase(raw)
                || string.Concat(raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant() == "anythinatmosphere");
        });

    /// <summary>The journal writes "No volcanism" sometimes and an empty string most of the time.</summary>
    public static bool ReportsVolcanism(string? raw)
    {
        var v = (raw ?? "").Trim().ToLowerInvariant();
        return !(v.Length == 0 || v == "none" || v == "no" || v.Contains("no volcanism"));
    }

    /// <summary>An unknown field is not volcanism.</summary>
    public static bool PresenceReportsVolcanism(string? raw)
    {
        if (raw is null) return false;
        var v = raw.Trim();
        return v.Length > 0 && !v.ToLowerInvariant().Contains("no volcanism");
    }

    private static string StripIntensity(string s)
    {
        var t = s.TrimStart();
        foreach (var w in new[] { "minor", "major" })
            if (t.StartsWith(w, StringComparison.Ordinal))
            {
                var rest = t[w.Length..];
                if (StartsWithWs(rest)) return " " + rest.TrimStart();
            }
        return s;
    }

    /// <summary>The volcanism mechanism without its intensity.</summary>
    public static string VolcanismKey(string? value)
    {
        var raw = (value ?? "").Trim().ToLowerInvariant();
        if (!ReportsVolcanism(raw)) return "none";
        var noWord = string.Join(" ", raw.Split(' ').Select(w => w == "volcanism" ? " " : w));
        var t = StripIntensity(noWord);
        t = new string(t.Select(c => AsciiAlnum(c) ? c : ' ').ToArray());
        t = StripIntensity(t);
        return string.Join(" ", t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static bool VolcanismMatchesFragments(string? journal, IReadOnlyList<string> frags)
    {
        var vol = (journal ?? "").Trim().ToLowerInvariant();
        if (frags.Any(f => f.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)))
            return !(vol.Length == 0 || vol.Contains("no volcanism"));
        if (vol.Length == 0) return false;
        var expanded = new List<string>();
        foreach (var x in frags)
        {
            var t = x.Trim().ToLowerInvariant();
            if (t.Length == 0) continue;
            expanded.Add(t);
            if (t.EndsWith("-based", StringComparison.Ordinal))
            {
                var b = t[..^6].Trim();
                if (b.Length > 0) expanded.Add(b);
            }
            if (t == "rocky") expanded.Add("rock");
        }
        return expanded.Any(f => vol.Contains(f));
    }

    private static string CollapseWs(string s) => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>One letter per star family (O B A F G K M L T Y, D, N, H, W, TTS, other).</summary>
    public static string? HostStarClassKey(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return null;
        var lo = CollapseWs(v.ToLowerInvariant());
        (string[] Pats, string Key)[] named =
        [
            (["supermassive black hole"], "H"),
            (["black hole"], "H"),
            (["neutron star"], "N"),
            (["white dwarf"], "D"),
            (["wolf-rayet", "wolf rayet", "wolfrayet"], "W"),
            (["t tauri", "ttauri"], "TTS"),
            (["herbig ae/be", "herbig aebe"], "A"),
            (["exotic"], "other"),
        ];
        foreach (var (pats, key) in named)
            if (pats.Any(p => lo.Contains(p))) return key;
        var upper = v.ToUpperInvariant();
        if (upper.StartsWith("TTS", StringComparison.Ordinal)) return "TTS";
        if (upper == "SUPERMASSIVEBLACKHOLE") return "H";
        foreach (var k in new[] { "D", "N", "H", "W" })
            if (upper.StartsWith(k, StringComparison.Ordinal)) return k;
        var first = upper[0];
        return "OBAFGKMLTY".Contains(first) ? first.ToString() : "other";
    }

    /// <summary>A Herbig Ae/Be star is "Ae", not "A".</summary>
    public static string? ColourStarClassKey(string? value)
    {
        var v = (value ?? "").Trim();
        var lo = v.ToLowerInvariant();
        if (v.Equals("aebe", StringComparison.OrdinalIgnoreCase) || lo.Contains("herbig ae/be") || lo.Contains("herbig aebe")) return "Ae";
        return HostStarClassKey(v);
    }

    public static List<string> SpectralKeys(string starType)
    {
        var s = starType.Trim();
        var keys = new List<string>();
        if (s.Length == 0) return keys;
        void Add(string k) { if (!keys.Contains(k)) keys.Add(k); }
        var upper = s.ToUpperInvariant();
        var ws = s.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (upper.StartsWith("TTS", StringComparison.Ordinal) || ws.Zip(ws.Skip(1)).Any(p => p.First == "t" && p.Second == "tauri")) Add("TTS");
        var compact = new string(upper.Where(c => c != ' ' && c != '/').ToArray());
        if (compact.StartsWith("AEBE", StringComparison.Ordinal)) Add("AEBE");
        var run = new string(s.TakeWhile(AsciiAlpha).ToArray());
        if (run.Length is >= 1 and <= 3 && s[run.Length..].TrimStart().StartsWith('(')) Add(run.ToUpperInvariant());
        if (keys.Count == 0)
        {
            for (var len = Math.Min(run.Length, 3); len >= 1; len--)
            {
                var next = s[len..];
                var nl = next.TrimStart().ToLowerInvariant();
                var ok = next.Length == 0
                    || char.IsWhiteSpace(next[0]) || next[0] == '/' || next[0] == ':' || next[0] == '_' || next[0] is >= '0' and <= '9'
                    || nl.StartsWith("star", StringComparison.Ordinal) || nl.StartsWith("dwarf", StringComparison.Ordinal);
                if (ok) { Add(s[..len].ToUpperInvariant()); break; }
            }
        }
        return keys;
    }

    public static string? PrimarySpectralLetter(string starType)
    {
        var keys = SpectralKeys(starType);
        if (keys.Count == 0) return null;
        if (keys.Contains("TTS")) return "TTS";
        var k = keys[0];
        return k.Length <= 3 ? k : k[..1];
    }

    /// <summary>EDEXO's planet class id for the classes biology grows on (giants fall through to the squashed text).</summary>
    public static string? PlanetClassId(string value)
    {
        var lowered = new string(value.ToLowerInvariant().Select(c => c is >= 'a' and <= 'z' ? c : ' ').ToArray());
        var s = string.Concat(lowered.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("body" or "world" or "planet" or "sudarsky")));
        if (s.Length == 0) return null;
        if (s.StartsWith("rockyice", StringComparison.Ordinal)) return "rockyice";
        if (s.StartsWith("highmetal", StringComparison.Ordinal)) return "hmc";
        if (s.StartsWith("metalrich", StringComparison.Ordinal)) return "metalrich";
        if (s == "rocky") return "rocky";
        if (s == "icy") return "icy";
        if (s.StartsWith("earthlike", StringComparison.Ordinal)) return "earthlike";
        if (s == "water") return "water";
        if (s is "ammonia" or "ammoniac") return "ammonia";
        if (s == "watergiantwithlife") return "watergiantlife";
        if (s == "watergiant") return "watergiant";
        if (s.Contains("gasgiantwithwater")) return "ggwater";
        if (s.Contains("gasgiantwithammonia")) return "ggammonia";
        if (s.StartsWith("heliumrich", StringComparison.Ordinal)) return "heliumrich";
        if (s.StartsWith("heliumgas", StringComparison.Ordinal)) return "helium";
        return null;
    }

    public static string PlanetClassKey(string value)
    {
        if (PlanetClassId(value) is { } id) return id;
        var t = new string(value.ToLowerInvariant().Select(c => AsciiAlnum(c) ? c : ' ').ToArray());
        return string.Join(" ", t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("body" or "world" or "planet")));
    }

    private static string? StripPrefixWs(string t, string w) =>
        t.StartsWith(w, StringComparison.Ordinal) && StartsWithWs(t[w.Length..]) ? t[w.Length..].TrimStart() : null;

    /// <summary>The coarse value the game plausibly keys on, for both spellings.</summary>
    public static string BucketCategorical(string path, string value)
    {
        var low = path.ToLowerInvariant();
        var v = value.Trim();
        if (low.Contains("volcanism"))
        {
            if (v.Length == 0) return "none";
            var t = v.ToLowerInvariant();
            foreach (var w in new[] { "minor", "major" })
                if (StripPrefixWs(t, w) is { } r) { t = r; break; }
            t = t.TrimEnd();
            if (t.EndsWith("volcanism", StringComparison.Ordinal)) t = t[..^9];
            t = t.Trim();
            return t.Length == 0 || t == "no" || t == "none" ? "none" : t;
        }
        if (v.Length == 0) return "";
        if (low.Contains("host_star") || low.Contains("spectral") || low.Contains("startype"))
            return HostStarClassKey(v) ?? "other";
        if (low.Contains("subtype") || low.Contains("planetclass"))
        {
            var s = Squash(v);
            return s.EndsWith("world", StringComparison.Ordinal) ? s[..^5] : s.EndsWith("body", StringComparison.Ordinal) ? s[..^4] : s;
        }
        if (low.Contains("atmosphere") && !low.Contains("composition"))
        {
            var t = v.ToLowerInvariant();
            if (t.StartsWith("hot ", StringComparison.Ordinal)) t = t[4..].TrimStart();
            foreach (var w in new[] { "thin ", "thick " })
                if (t.StartsWith(w, StringComparison.Ordinal)) { t = t[w.Length..].TrimStart(); break; }
            t = t.TrimEnd();
            if (t.EndsWith(" atmosphere", StringComparison.Ordinal)) t = t[..^11];
            var s = Squash(t);
            if (s.EndsWith("rich", StringComparison.Ordinal)) s = s[..^4];
            return s.Length == 0 ? "none" : s;
        }
        return v;
    }

    private static readonly string[] OmitWords =
    [
        "axialtilt", "axial_tilt", "ring", "rings", "systemaddress", "system_address", "id64", "bodyid", "parentbodyid", "stellarbodyid", "marketid",
        "edsystemsaddress", "commander", "cmdr", "timestamp", "recordedat", "updatedat", "date", "gameversion", "fileheader", "systemname",
    ];

    /// <summary>Profile paths that say nothing about where a species grows.</summary>
    public static bool OmitSciencePath(string path)
    {
        var p = path.Trim().ToLowerInvariant().Replace('\\', '/');
        if (p.Length == 0) return true;
        var w = new List<string>();
        var sb = new StringBuilder();
        foreach (var c in p)
        {
            if (AsciiAlnum(c) || c == '_') sb.Append(c);
            else if (sb.Length > 0) { w.Add(sb.ToString()); sb.Clear(); }
        }
        if (sb.Length > 0) w.Add(sb.ToString());
        bool Bounded(string needle)
        {
            var i = 0;
            while ((i = p.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                var after = i + needle.Length;
                if (after >= p.Length || !(AsciiAlnum(p[after]) || p[after] == '_')) return true;
                i++;
            }
            return false;
        }
        return OmitWords.Any(w.Contains) || w.Contains("landable") || w.Contains("islandable")
            || p.Contains("axial tilt") || p.Contains("axial-tilt") || Bounded("body.id") || Bounded("body.name")
            || p == "name" || p.EndsWith(".name", StringComparison.Ordinal);
    }

    private static string Take(string s, int n) => s.Length <= n ? s : s[..n];

    public static string BodyTypePlanetClass(string subType)
    {
        var t = subType.ToLowerInvariant();
        if (t.Contains("gas giant") || t.Contains("water giant")) return PlanetClassId(subType) ?? Take(Squash(t), 14);
        if (t.Contains("rocky ice")) return "rockyice";
        if (t.Contains("high metal")) return "hmc";
        if (t.Contains("metal rich") || t.Contains("metal-rich")) return "metalrich";
        if (t.StartsWith("icy", StringComparison.Ordinal)) return "icy";
        if (t.StartsWith("rocky", StringComparison.Ordinal)) return "rocky";
        if (t.Contains("water world")) return "water";
        if (t.Contains("earth")) return "earthlike";
        if (t.Contains("ammonia")) return "ammoniaworld";
        var s = Take(Squash(t), 14);
        return s.Length == 0 ? "?" : s;
    }

    public static string BodyTypeAtmosphere(string atmosphereType)
    {
        var raw = FoldSpellingLower(atmosphereType);
        while (true)
        {
            var t = raw.TrimStart();
            var cut = false;
            foreach (var w in new[] { "hot", "thin", "thick" })
                if (StripPrefixWs(t, w) is { } r) { raw = r; cut = true; break; }
            if (!cut) break;
        }
        var u = raw.TrimEnd();
        if (u.EndsWith(" atmosphere", StringComparison.Ordinal)) u = u[..^11];
        var key = Squash(u);
        if (key.EndsWith("rich", StringComparison.Ordinal)) key = key[..^4];
        return key.Length == 0 || key == "no" || key == "none" ? "none" : key;
    }

    public static string BodyTypeVolcanism(string volcanism)
    {
        var t = volcanism.Trim().ToLowerInvariant();
        if (!ReportsVolcanism(t)) return "none";
        var s = t;
        foreach (var w in new[] { "minor ", "major " })
            if (s.StartsWith(w, StringComparison.Ordinal)) { s = s[w.Length..].TrimStart(); break; }
        s = s.TrimEnd();
        if (s.EndsWith("volcanism", StringComparison.Ordinal)) s = s[..^9];
        var k = Squash(s);
        return k.Length == 0 || k == "no" || k == "none" ? "none" : k;
    }

    public static string GenusFold(string s) => Squash(s);

    public static List<string> GenusVariantKeys(string s)
    {
        var f = GenusFold(s);
        if (f.Length == 0) return [];
        var o = new List<string> { f };
        if (f.EndsWith('s') && f.Length > 3) o.Add(f[..^1]);
        if (f.Length > 3 && !f.EndsWith('s')) o.Add(f + "s");
        return o;
    }

    /// <summary>Genus name for a journal codex genus symbol ("$Codex_Ent_Shrubs_Genus_Name;" → "Frutexa").</summary>
    public static string? GenusNameForCodexToken(string token) => token.Trim().TrimEnd(';') switch
    {
        "$Codex_Ent_Aleoids_Genus_Name" => "Aleoida",
        "$Codex_Ent_Bacterial_Genus_Name" => "Bacterium",
        "$Codex_Ent_Cactoid_Genus_Name" => "Cactoida",
        "$Codex_Ent_Clypeus_Genus_Name" => "Clypeus",
        "$Codex_Ent_Conchas_Genus_Name" => "Concha",
        "$Codex_Ent_Cone_Name" => "Bark Mounds",
        "$Codex_Ent_Electricae_Genus_Name" => "Electricae",
        "$Codex_Ent_Fonticulus_Genus_Name" => "Fonticulua",
        "$Codex_Ent_Fumerolas_Genus_Name" => "Fumerola",
        "$Codex_Ent_Fungoids_Genus_Name" => "Fungoida",
        "$Codex_Ent_Osseus_Genus_Name" => "Osseus",
        "$Codex_Ent_Recepta_Genus_Name" => "Recepta",
        "$Codex_Ent_Shrubs_Genus_Name" => "Frutexa",
        "$Codex_Ent_Sphere_Name" => "Anemone",
        "$Codex_Ent_Stratum_Genus_Name" => "Stratum",
        "$Codex_Ent_Tubus_Genus_Name" => "Tubus",
        "$Codex_Ent_Tussocks_Genus_Name" => "Tussock",
        "$Codex_Ent_Brancae_Name" => "Brain Tree",
        "$Codex_Ent_Ground_Struct_Ice_Name" => "Crystalline Shards",
        "$Codex_Ent_Vents_Name" => "Amphora Plant",
        "$Codex_Ent_Tube_Name" => "Sinuous Tubers",
        _ => null,
    };

    /// <summary>"Brain Tree Aureum" → "Aureum Brain Tree" (the game's order for the colour-first genera).</summary>
    public static string GameOrderSpeciesName(string name)
    {
        var lo = name.Trim().ToLowerInvariant();
        foreach (var g in new[] { "brain tree", "sinuous tubers" })
        {
            if (!lo.StartsWith(g, StringComparison.Ordinal)) continue;
            var rest = lo[g.Length..].Trim();
            if (rest.Length > 0 && !rest.Contains(' '))
            {
                var orig = name.Trim();
                return $"{orig[^rest.Length..]} {orig[..g.Length]}";
            }
        }
        return name;
    }
}
