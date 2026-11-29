using System.Globalization;
using System.Text;

namespace EdVektor.Services.Feedback;

/// <summary>
/// A bug report as a prefilled GitHub "new issue" page. Nothing is posted by the app and no token exists in it:
/// the browser opens the form and the person sends it with their own GitHub account.
/// </summary>
public static class BugReport
{
    public const string Repository = "WeeRuz/ed-vektor";
    public const int MaxTitle = 120;
    public const int MaxText = 2000;

    /// <summary>Longest URL handed to the browser; GitHub and browsers refuse much more than this.</summary>
    private const int MaxUrl = 7500;

    /// <summary>What the person wrote, and what the app can tell about itself.</summary>
    public sealed record Input(string Title, string What, string Steps, string? Info);

    /// <summary>The issue text in Markdown.</summary>
    public static string Body(Input input)
    {
        var sb = new StringBuilder();
        sb.Append("**What happened**\n").Append(OrDefault(Clean(input.What, MaxText), "_(not filled in)_")).Append("\n\n");
        sb.Append("**How to make it happen again**\n").Append(OrDefault(Clean(input.Steps, MaxText), "_(not filled in)_")).Append('\n');
        if (!string.IsNullOrWhiteSpace(input.Info))
            sb.Append("\n**About my setup**\n").Append(input.Info!.Trim()).Append('\n');
        return sb.ToString();
    }

    public static string Title(Input input) => OrDefault(Clean(input.Title, MaxTitle, keepNewlines: false), "Bug report");

    /// <summary>The new-issue address with title, text and the bug label filled in. Shortens the text if the address would get too long.</summary>
    public static string Url(Input input)
    {
        var body = Body(input);
        var url = Build(Title(input), body);
        while (url.Length > MaxUrl && body.Length > 200)
        {
            body = body[..(int)(body.Length * 0.85)].TrimEnd() + "\n\n_(cut: too long for a link, the rest is in the app)_";
            url = Build(Title(input), body);
        }
        return url;
    }

    /// <summary>The setup lines: version, system, open page. No journal data, no names, no keys.</summary>
    public static string Info(string version, string system, string runtime, string page, bool fromSource) =>
        string.Join('\n',
            $"- ED Vektor: {version}{(fromSource ? " (run from source)" : "")}",
            $"- System: {system}",
            $"- Runtime: {runtime}",
            $"- Open page: {page}");

    private static string Build(string title, string body) =>
        $"https://github.com/{Repository}/issues/new?labels=bug&title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";

    private static string OrDefault(string text, string fallback) => text.Length == 0 ? fallback : text;

    /// <summary>Drops control characters and invisible direction marks, trims, caps the length.</summary>
    public static string Clean(string? text, int max, bool keepNewlines = true)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(Math.Min(text.Length, max));
        foreach (var c in text.ReplaceLineEndings("\n"))
        {
            if (c == '\n') sb.Append(keepNewlines ? '\n' : ' ');
            else if (c == '\t') sb.Append(' ');
            else if (char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format) continue;
            else sb.Append(c);
            if (sb.Length >= max) break;
        }
        return sb.ToString().Trim();
    }
}

/// <summary>The unsent report, kept so it is still there after a restart (Settings › Report a bug).</summary>
public sealed class BugReportSettings
{
    public string Title { get; set; } = "";
    public string What { get; set; } = "";
    public string Steps { get; set; } = "";
    public bool IncludeInfo { get; set; } = true;

    public BugReportSettings Normalize()
    {
        Title = BugReport.Clean(Title, BugReport.MaxTitle, keepNewlines: false);
        What = BugReport.Clean(What, BugReport.MaxText);
        Steps = BugReport.Clean(Steps, BugReport.MaxText);
        return this;
    }
}
