using System.Net;
using System.Text.Json;

namespace EdVektor.Services.Updates;

/// <summary>One release on GitHub, with the Windows zip the release workflow attached to it.</summary>
/// <param name="Sha256">The zip's SHA-256 as GitHub gives it (lower-case hex), or null when GitHub gives none.</param>
public sealed record Release(
    AppVersion Version,
    string Tag,
    string Name,
    string Notes,
    string PageUrl,
    DateTimeOffset? Published,
    string? AssetName,
    string? AssetUrl,
    long AssetSize,
    string? Sha256);

public enum CheckOutcome
{
    /// <summary>GitHub answered; <see cref="CheckResult.Newer"/> says what is new.</summary>
    Ok,
    /// <summary>No releases to see: none made yet, or the repository is private (GitHub answers 404 then).</summary>
    NoReleases,
    /// <summary>GitHub's hourly limit for apps without a login is used up.</summary>
    RateLimited,
    /// <summary>GitHub could not be reached, was slow or answered with something unexpected.</summary>
    Failed,
}

/// <param name="Newer">Releases newer than the running version, newest first. Empty: up to date.</param>
/// <param name="Latest">The newest release there is, newer or not.</param>
public sealed record CheckResult(CheckOutcome Outcome, IReadOnlyList<Release> Newer, Release? Latest, string? Error = null)
{
    public static CheckResult Fail(CheckOutcome outcome, string? error = null) => new(outcome, [], null, error);
}

/// <summary>
/// Asks GitHub which releases of ED Vektor there are (the release workflow makes one for each version tag, with
/// EDVektor-&lt;tag&gt;-win-x64.zip attached). Only reads; never logs in, so it sees only a public repository.
/// </summary>
public sealed class ReleaseFeed(HttpClient http, string repository = ReleaseFeed.Repository)
{
    public const string Repository = "WeeRuz/elite-dangerous-helper-app";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public string ReleasesPage => $"https://github.com/{repository}/releases";

    /// <summary>
    /// Newer releases than <paramref name="current"/>. Pre-releases count only when the running version is one
    /// itself, so a normal version is only offered normal releases.
    /// </summary>
    public async Task<CheckResult> CheckAsync(AppVersion current, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repository}/releases?per_page=20");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return CheckResult.Fail(CheckOutcome.NoReleases);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                && response.Headers.TryGetValues("x-ratelimit-remaining", out var left) && left.FirstOrDefault() == "0")
                return CheckResult.Fail(CheckOutcome.RateLimited);
            if (!response.IsSuccessStatusCode)
                return CheckResult.Fail(CheckOutcome.Failed, $"GitHub answered {(int)response.StatusCode}");
            var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return Pick(Parse(json), current);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return CheckResult.Fail(CheckOutcome.Failed, "GitHub did not answer in time");
        }
        catch (HttpRequestException ex)
        {
            return CheckResult.Fail(CheckOutcome.Failed, ex.Message);
        }
        catch (JsonException)
        {
            return CheckResult.Fail(CheckOutcome.Failed, "GitHub's answer could not be read");
        }
    }

    internal static CheckResult Pick(IReadOnlyList<Release> all, AppVersion current)
    {
        var usable = all.Where(r => current.IsPrerelease || !r.Version.IsPrerelease)
            .OrderByDescending(r => r.Version).ToList();
        if (usable.Count == 0) return CheckResult.Fail(CheckOutcome.NoReleases);
        var newer = usable.Where(r => r.Version > current).ToList();
        return new CheckResult(CheckOutcome.Ok, newer, usable[0]);
    }

    /// <summary>The releases in GitHub's answer; drafts and tags that are not versions are left out.</summary>
    internal static List<Release> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<Release>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (Bool(r, "draft")) continue;
            var tag = Str(r, "tag_name");
            if (AppVersion.Parse(tag) is not { } version) continue;
            // A release marked pre-release on GitHub counts as one, even with a plain version tag.
            if (Bool(r, "prerelease") && !version.IsPrerelease) version = version with { Prerelease = "pre" };

            string? assetName = null, assetUrl = null, sha = null;
            long size = 0;
            if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    var name = Str(a, "name");
                    if (name is null || !name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase)) continue;
                    assetName = name;
                    assetUrl = Str(a, "browser_download_url");
                    size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                    var digest = Str(a, "digest");
                    if (digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        sha = digest[7..].ToLowerInvariant();
                    break;
                }

            DateTimeOffset? published = DateTimeOffset.TryParse(Str(r, "published_at"),
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var p) ? p : null;
            list.Add(new Release(version, tag!, Str(r, "name") is { Length: > 0 } n2 ? n2 : tag!, Str(r, "body") ?? "",
                Str(r, "html_url") ?? "", published, assetName, assetUrl, size, sha));
        }
        return list;
    }

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
}
