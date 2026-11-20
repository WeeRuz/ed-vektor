using System.Globalization;
using System.Text.RegularExpressions;

namespace EdHelper.Journal;

/// <summary>Finding, ordering and reading journal files.</summary>
public static partial class JournalFiles
{
    /// <summary>True if <paramref name="folder"/> exists and holds at least one journal file.</summary>
    public static bool HasJournals(string folder) =>
        Directory.Exists(folder) && Directory.EnumerateFiles(folder, "Journal.*.log").Any();

    /// <summary>Journal files in <paramref name="folder"/>, oldest first. Empty if the folder is missing.</summary>
    public static IReadOnlyList<string> List(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        try
        {
            return Directory.EnumerateFiles(folder, "Journal.*.log")
                .Select(f => (File: f, Key: SortKey(f)))
                .OrderBy(x => x.Key)
                .ThenBy(x => x.File, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.File)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// When the file was started. The name holds it, in one of two formats:
    /// "Journal.2024-03-01T193015.01.log" (since 2021) and "Journal.200301193015.01.log" (before).
    /// </summary>
    internal static DateTime SortKey(string path)
    {
        var m = NamePattern().Match(Path.GetFileName(path));
        if (m.Success)
        {
            var stamp = m.Groups["new"].Success ? m.Groups["new"].Value : m.Groups["old"].Value;
            string[] formats = ["yyyy-MM-ddTHHmmss", "yyMMddHHmmss"];
            if (DateTime.TryParseExact(stamp, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                return t.AddTicks(int.Parse(m.Groups["part"].Value, CultureInfo.InvariantCulture));
        }
        try { return File.GetLastWriteTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }

    [GeneratedRegex(@"^Journal\.(?:(?<new>\d{4}-\d{2}-\d{2}T\d{6})|(?<old>\d{12}))\.(?<part>\d+)\.log$", RegexOptions.IgnoreCase)]
    private static partial Regex NamePattern();

    /// <summary>Opens a journal file for reading while the game keeps writing to it.</summary>
    public static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024);

    /// <summary>The raw JSON of <paramref name="entry"/>, read back from its file; null if that fails.</summary>
    public static string? ReadLine(JournalEntry entry)
    {
        try
        {
            using var fs = OpenShared(entry.File);
            fs.Seek(entry.Offset, SeekOrigin.Begin);
            var buffer = new byte[entry.Length];
            fs.ReadExactly(buffer);
            return System.Text.Encoding.UTF8.GetString(buffer);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException)
        {
            return null;
        }
    }
}
