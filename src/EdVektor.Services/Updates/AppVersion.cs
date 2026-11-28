using System.Globalization;

namespace EdVektor.Services.Updates;

/// <summary>
/// A release version as the tags give it: "v0.3.0", "0.3.0", "1.0.0-beta.2". Build metadata ("+abc123") is ignored.
/// A pre-release comes before its release (1.0.0-beta &lt; 1.0.0), as in semantic versioning.
/// </summary>
public sealed record AppVersion(int Major, int Minor, int Patch, int Build, string Prerelease) : IComparable<AppVersion>
{
    public bool IsPrerelease => Prerelease.Length > 0;

    public static AppVersion? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        if (t.StartsWith('v') || t.StartsWith('V')) t = t[1..];
        var plus = t.IndexOf('+');
        if (plus >= 0) t = t[..plus];
        var dash = t.IndexOf('-');
        var pre = dash >= 0 ? t[(dash + 1)..] : "";
        var core = dash >= 0 ? t[..dash] : t;
        var parts = core.Split('.');
        if (parts.Length is < 1 or > 4) return null;
        var n = new int[4];
        for (var i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return null;
        return new AppVersion(n[0], n[1], n[2], n[3], pre);
    }

    public int CompareTo(AppVersion? other)
    {
        if (other is null) return 1;
        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c == 0) c = Build.CompareTo(other.Build);
        if (c != 0) return c;
        if (IsPrerelease != other.IsPrerelease) return IsPrerelease ? -1 : 1;
        return ComparePrerelease(Prerelease, other.Prerelease);
    }

    // beta.2 < beta.10 < rc.1: numbers as numbers, words as text, a shorter list first.
    private static int ComparePrerelease(string a, string b)
    {
        var x = a.Split('.');
        var y = b.Split('.');
        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            var xn = int.TryParse(x[i], NumberStyles.None, CultureInfo.InvariantCulture, out var xi);
            var yn = int.TryParse(y[i], NumberStyles.None, CultureInfo.InvariantCulture, out var yi);
            var c = xn && yn ? xi.CompareTo(yi)
                : xn ? -1
                : yn ? 1
                : string.CompareOrdinal(x[i], y[i]);
            if (c != 0) return c;
        }
        return x.Length.CompareTo(y.Length);
    }

    public static bool operator >(AppVersion a, AppVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(AppVersion a, AppVersion b) => a.CompareTo(b) < 0;
    public static bool operator >=(AppVersion a, AppVersion b) => a.CompareTo(b) >= 0;
    public static bool operator <=(AppVersion a, AppVersion b) => a.CompareTo(b) <= 0;

    public override string ToString()
    {
        var s = Build > 0 ? $"{Major}.{Minor}.{Patch}.{Build}" : $"{Major}.{Minor}.{Patch}";
        return IsPrerelease ? $"{s}-{Prerelease}" : s;
    }
}
