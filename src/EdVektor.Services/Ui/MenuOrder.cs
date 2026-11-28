using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdVektor.Services.Ui;

/// <summary>
/// The menu as you laid it out yourself (System › Menu editor): the groups in order, each with its name, icon and pages.
/// Saved as menu.json next to settings.json, so it can be read and handed on.
/// </summary>
public sealed class MenuFile
{
    public int Version { get; set; } = 1;
    public List<MenuGroupEntry> Groups { get; set; } = [];
}

/// <summary>One menu group: its name, the resource key of its icon and its pages (section ids) in order.</summary>
public sealed class MenuGroupEntry
{
    public string Name { get; set; } = "";
    public string? Icon { get; set; }
    public List<string> Pages { get; set; } = [];

    public MenuGroupEntry Copy() => new() { Name = Name, Icon = Icon, Pages = [.. Pages] };
}

/// <summary>Makes a saved menu fit the pages the app has now, and reads and writes menu.json.</summary>
public static class MenuOrder
{
    /// <summary>The longest group name.</summary>
    public const int MaxName = 24;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// The menu to show: the saved one where it can be, the default where not. Every page is in it exactly once:
    /// pages the app no longer has and second copies are dropped, and a page missing from the saved menu (a new page
    /// since it was saved) goes into the group of the same name as its default group, or into that group added at the
    /// end. Groups keep their place even when empty (the editor shows them; the menu leaves empty ones out). Names
    /// are cleaned (<see cref="CleanName"/>); a group with no name left is called "Group".
    /// </summary>
    public static List<MenuGroupEntry> Resolve(MenuFile? saved, IReadOnlyList<MenuGroupEntry> defaults)
    {
        if (saved?.Groups is not { Count: > 0 }) return [.. defaults.Select(g => g.Copy())];
        var known = new HashSet<string>(defaults.SelectMany(g => g.Pages), StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<MenuGroupEntry>();
        foreach (var g in saved.Groups)
        {
            if (g is null) continue;
            var name = CleanName(g.Name);
            result.Add(new MenuGroupEntry
            {
                Name = name.Length == 0 ? "Group" : name,
                Icon = string.IsNullOrWhiteSpace(g.Icon) ? defaults.FirstOrDefault(d => Same(d.Name, name))?.Icon : g.Icon.Trim(),
                Pages = [.. (g.Pages ?? []).Where(p => p is not null && known.Contains(p) && seen.Add(p))],
            });
        }
        foreach (var d in defaults)
            foreach (var page in d.Pages.Where(p => !seen.Contains(p)))
            {
                var home = result.FirstOrDefault(r => Same(r.Name, d.Name));
                if (home is null) result.Add(home = new MenuGroupEntry { Name = d.Name, Icon = d.Icon });
                home.Pages.Add(page);
                seen.Add(page);
            }
        return result;
    }

    /// <summary>The same menu as the default one (so nothing needs saving).</summary>
    public static bool IsDefault(IReadOnlyList<MenuGroupEntry> menu, IReadOnlyList<MenuGroupEntry> defaults) =>
        menu.Count == defaults.Count && menu.Zip(defaults).All(p =>
            p.First.Name == p.Second.Name && p.First.Icon == p.Second.Icon && p.First.Pages.SequenceEqual(p.Second.Pages));

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A typed group name made safe: what could inject something goes (markup brackets, backslash, backtick, braces,
    /// control characters, invisible formatting and direction marks, broken surrogates), other characters stay. Spaces
    /// are collapsed, the name trimmed and cut at <see cref="MaxName"/>.
    /// </summary>
    public static string CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var sb = new StringBuilder(name.Length);
        var space = false;
        for (var i = 0; i < name.Length; i++)
        {
            var ch = name[i];
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                space = sb.Length > 0;
                continue;
            }
            string part;
            if (char.IsHighSurrogate(ch) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1])) part = new string([ch, name[++i]]);
            else if (char.IsSurrogate(ch) || "<>\\`{}".Contains(ch) || char.GetUnicodeCategory(ch) == UnicodeCategory.Format) continue;
            else part = ch.ToString();
            if (space) sb.Append(' ');
            space = false;
            sb.Append(part);
        }
        var text = sb.ToString();
        if (text.Length > MaxName)
            text = text[..(char.IsHighSurrogate(text[MaxName - 1]) ? MaxName - 1 : MaxName)].TrimEnd();
        return text;
    }

    /// <summary>The saved menu, or null when there is none or it cannot be read.</summary>
    public static MenuFile? Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<MenuFile>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine($"Could not read the menu from {path}, using the default: {ex.Message}");
            return null;
        }
    }

    public static string ToJson(IReadOnlyList<MenuGroupEntry> menu) =>
        JsonSerializer.Serialize(new MenuFile { Groups = [.. menu.Select(g => g.Copy())] }, Json);

    /// <summary>Writes the menu (via a temporary file, so a crash never leaves half a file).</summary>
    public static void Save(string path, IReadOnlyList<MenuGroupEntry> menu)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, ToJson(menu));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not save the menu to {path}: {ex.Message}");
        }
    }

    /// <summary>Removes the saved menu, so the default one is used.</summary>
    public static void Delete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not remove {path}: {ex.Message}");
        }
    }
}
