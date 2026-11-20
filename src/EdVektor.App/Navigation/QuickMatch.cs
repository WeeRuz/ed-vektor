namespace EdVektor.App.Navigation;

/// <summary>Scores how well a typed query matches a section, for the quick switcher.</summary>
public static class QuickMatch
{
    /// <summary>0 = no match. Higher is better. An empty query matches everything equally.</summary>
    public static int Score(string query, Section section)
    {
        if (string.IsNullOrWhiteSpace(query)) return 1;
        var q = query.Trim();
        var title = section.Title;

        if (title.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 100;
        if (Words(title).Any(w => w.StartsWith(q, StringComparison.OrdinalIgnoreCase))) return 80;
        if (title.Contains(q, StringComparison.OrdinalIgnoreCase)) return 60;
        if (Initials(title).StartsWith(q, StringComparison.OrdinalIgnoreCase) && q.Length > 1) return 50;
        if (Words(section.Keywords).Any(w => w.StartsWith(q, StringComparison.OrdinalIgnoreCase))) return 40;
        if (section.Group.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 30;
        if (IsSubsequence(q, title)) return 20;
        return 0;
    }

    private static string[] Words(string s) =>
        s.Split([' ', '&', '-', '/'], StringSplitOptions.RemoveEmptyEntries);

    private static string Initials(string s) => string.Concat(Words(s).Select(w => w[0]));

    /// <summary>"exb" matches "Exobiology": the letters appear in order.</summary>
    private static bool IsSubsequence(string q, string s)
    {
        var i = 0;
        foreach (var c in s)
        {
            if (i < q.Length && char.ToLowerInvariant(c) == char.ToLowerInvariant(q[i])) i++;
        }
        return i == q.Length;
    }
}
