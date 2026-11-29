using System.Text;
using System.Text.RegularExpressions;

namespace EdVektor.Services.Updates;

/// <summary>Release notes (GitHub markdown) as plain text for the app: headings, bullets and links made readable.</summary>
public static partial class ReleaseNotes
{
    public static string ToPlainText(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var sb = new StringBuilder();
        var blank = false;
        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("<!--", StringComparison.Ordinal)) continue;
            if (line.Length == 0)
            {
                if (sb.Length > 0) blank = true;
                continue;
            }
            var heading = Heading().Match(line);
            if (heading.Success) line = heading.Groups[1].Value.ToUpperInvariant();
            else if (Bullet().Match(line) is { Success: true } bullet) line = bullet.Groups[1].Value + "• " + bullet.Groups[2].Value;

            line = Link().Replace(line, "$1");      // [text](url) -> text
            line = Bold().Replace(line, "$2");      // **text**, __text__ -> text
            line = line.Replace("`", "");
            // GitHub's generated notes end each line with "by @user in https://github.com/.../pull/12": keep "#12".
            line = PullLink().Replace(line, "#$1");
            line = CompareLink().Replace(line, "$1");

            if (blank) sb.Append('\n');
            blank = false;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(line);
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+(.*?)\s*#*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(\s*)[-*+]\s+(.*)$")]
    private static partial Regex Bullet();

    [GeneratedRegex(@"\[([^\]]+)\]\((?:[^)]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"(\*\*|__)(.+?)\1")]
    private static partial Regex Bold();

    [GeneratedRegex(@"https://github\.com/[^/\s]+/[^/\s]+/compare/(\S+)")]
    private static partial Regex CompareLink();

    [GeneratedRegex(@"https://github\.com/[^/\s]+/[^/\s]+/pull/(\d+)")]
    private static partial Regex PullLink();
}
