using System.Globalization;

namespace EdVektor.App.Services;

/// <summary>Number formats used across the app (always with the invariant culture's separators).</summary>
public static class Format
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>"1,234,567,890 CR".</summary>
    public static string Credits(long value) => value.ToString("#,0", Inv) + " CR";

    /// <summary>"12.4M CR", "850k CR", "1.23B CR".</summary>
    public static string CreditsShort(long value) => Short(value) + " CR";

    /// <summary>"1.2k", "34.5M".</summary>
    /// <summary>"just now", "5 min ago", "3 h ago", "2 days ago".</summary>
    public static string Ago(DateTimeOffset when, DateTimeOffset? now = null)
    {
        var d = (now ?? DateTimeOffset.UtcNow) - when;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) return $"{(int)d.TotalMinutes} min ago";
        if (d < TimeSpan.FromDays(1)) return $"{(int)d.TotalHours} h ago";
        var days = (int)d.TotalDays;
        return days == 1 ? "1 day ago" : $"{days} days ago";
    }

    public static string Count(long value) => value < 1000 ? value.ToString(Inv) : Short(value);

    public static string Bytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => (bytes / 1024.0).ToString("0.#", Inv) + " KB",
        < 1024L * 1024 * 1024 => (bytes / 1024.0 / 1024).ToString("0.#", Inv) + " MB",
        _ => (bytes / 1024.0 / 1024 / 1024).ToString("0.##", Inv) + " GB",
    };

    private static string Short(long value)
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
        var fmt = Math.Abs(v) >= 100 ? "0" : Math.Abs(v) >= 10 ? "0.#" : "0.##";
        return v.ToString(fmt, Inv) + suffix;
    }
}
