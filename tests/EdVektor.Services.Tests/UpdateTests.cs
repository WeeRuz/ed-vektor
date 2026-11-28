using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using EdVektor.Services.Updates;

namespace EdVektor.Services.Tests;

/// <summary>Updates: never against GitHub itself; a fake answers instead.</summary>
public class UpdateTests
{
    private static AppVersion V(string s) => AppVersion.Parse(s)!;

    [Fact]
    public void Versions_compare_like_semver()
    {
        Assert.True(V("v0.3.0") > V("0.2.9"));
        Assert.True(V("0.10.0") > V("0.9.0"));
        Assert.True(V("1.0.0") > V("1.0.0-beta.2"));
        Assert.True(V("1.0.0-beta.10") > V("1.0.0-beta.2"));
        Assert.True(V("1.0.0-rc.1") > V("1.0.0-beta.9"));
        Assert.Equal(0, V("0.2.0+abc123").CompareTo(V("v0.2.0")));
        Assert.True(V("0.2.0.1") > V("0.2.0"));
        Assert.Null(AppVersion.Parse("latest"));
        Assert.Null(AppVersion.Parse(""));
        Assert.Equal("1.2.3-beta", V("V1.2.3-beta+x").ToString());
    }

    private const string Releases = """
    [
      {"tag_name":"v0.4.0-beta.1","name":"","draft":false,"prerelease":true,"body":"beta","html_url":"https://github.com/o/r/releases/tag/v0.4.0-beta.1","published_at":"2026-12-02T10:00:00Z","assets":[]},
      {"tag_name":"v0.3.0","name":"v0.3.0","draft":false,"prerelease":false,"body":"## What's Changed\n* Add updates by @WeeRuz in https://github.com/o/r/pull/130","html_url":"https://github.com/o/r/releases/tag/v0.3.0","published_at":"2026-12-01T10:00:00Z",
       "assets":[{"name":"EDVektor-v0.3.0-win-x64.zip","browser_download_url":"https://github.com/o/r/releases/download/v0.3.0/EDVektor-v0.3.0-win-x64.zip","size":1234,"digest":"sha256:ABCDEF"}]},
      {"tag_name":"v0.5.0","draft":true,"prerelease":false,"assets":[]},
      {"tag_name":"v0.2.0","name":"Second","draft":false,"prerelease":false,"body":"two","html_url":"x","assets":[]},
      {"tag_name":"nightly","draft":false,"prerelease":false,"assets":[]}
    ]
    """;

    [Fact]
    public void Releases_are_read_and_drafts_and_odd_tags_left_out()
    {
        var all = ReleaseFeed.Parse(Releases);
        Assert.Equal(["v0.4.0-beta.1", "v0.3.0", "v0.2.0"], all.Select(r => r.Tag));
        var r3 = all[1];
        Assert.Equal("EDVektor-v0.3.0-win-x64.zip", r3.AssetName);
        Assert.Equal(1234, r3.AssetSize);
        Assert.Equal("abcdef", r3.Sha256);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), r3.Published);
        Assert.Equal("v0.4.0-beta.1", all[0].Name);
    }

    [Fact]
    public void Only_newer_releases_are_offered_and_pre_releases_only_to_pre_releases()
    {
        var all = ReleaseFeed.Parse(Releases);
        var normal = ReleaseFeed.Pick(all, V("0.1.0"));
        Assert.Equal(CheckOutcome.Ok, normal.Outcome);
        Assert.Equal(["v0.3.0", "v0.2.0"], normal.Newer.Select(r => r.Tag));

        Assert.Empty(ReleaseFeed.Pick(all, V("0.3.0")).Newer);
        Assert.Equal("v0.4.0-beta.1", ReleaseFeed.Pick(all, V("0.3.1-dev")).Newer.Single().Tag);
        Assert.Equal(CheckOutcome.NoReleases, ReleaseFeed.Pick([], V("0.1.0")).Outcome);
    }

    [Fact]
    public async Task A_private_or_empty_repository_is_no_releases_not_an_error()
    {
        var http = new FakeHttp { Answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound) };
        var result = await new ReleaseFeed(new HttpClient(http)).CheckAsync(V("0.1.0"));
        Assert.Equal(CheckOutcome.NoReleases, result.Outcome);
        Assert.Equal("https://api.github.com/repos/WeeRuz/elite-dangerous-helper-app/releases?per_page=20",
            http.Requests.Single().Request.RequestUri!.ToString());
    }

    [Fact]
    public async Task GitHub_limits_and_failures_are_told_apart()
    {
        var limited = new FakeHttp
        {
            Answer = _ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.Forbidden);
                r.Headers.Add("x-ratelimit-remaining", "0");
                return r;
            },
        };
        Assert.Equal(CheckOutcome.RateLimited, (await new ReleaseFeed(new HttpClient(limited)).CheckAsync(V("0.1.0"))).Outcome);

        var down = new FakeHttp { Answer = _ => throw new HttpRequestException("no route") };
        Assert.Equal(CheckOutcome.Failed, (await new ReleaseFeed(new HttpClient(down)).CheckAsync(V("0.1.0"))).Outcome);

        var junk = new FakeHttp { Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>") } };
        Assert.Equal(CheckOutcome.Failed, (await new ReleaseFeed(new HttpClient(junk)).CheckAsync(V("0.1.0"))).Outcome);

        var ok = new FakeHttp { Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Releases) } };
        var found = await new ReleaseFeed(new HttpClient(ok)).CheckAsync(V("0.2.0"));
        Assert.Equal("v0.3.0", found.Newer.Single().Tag);
    }

    [Fact]
    public void Release_notes_become_plain_text()
    {
        var text = ReleaseNotes.ToPlainText(
            "<!-- Release notes generated -->\r\n## What's Changed\r\n* Add **updates** by @WeeRuz in https://github.com/o/r/pull/130\r\n\r\n\r\n"
            + "**Full Changelog**: [v0.2.0...v0.3.0](https://github.com/o/r/compare/v0.2.0...v0.3.0)");
        Assert.Equal("WHAT'S CHANGED\n• Add updates by @WeeRuz in #130\n\nFull Changelog: v0.2.0...v0.3.0", text);
        Assert.Equal("", ReleaseNotes.ToPlainText(null));
        Assert.Equal("Full Changelog: v0.1.0...v0.2.0",
            ReleaseNotes.ToPlainText("**Full Changelog**: https://github.com/o/r/compare/v0.1.0...v0.2.0"));
    }

    // ---- Installing, in a temp folder standing in for the app's ----

    private sealed class TempApp : IDisposable
    {
        public string Folder { get; } = Path.Combine(Path.GetTempPath(), "edv-update-" + Guid.NewGuid().ToString("N"));
        public TempApp()
        {
            Directory.CreateDirectory(Path.Combine(Folder, "licenses"));
            File.WriteAllText(Path.Combine(Folder, "EDVektor.exe"), "old exe");
            File.WriteAllText(Path.Combine(Folder, "licenses", "EDEXO.txt"), "old licence");
            File.WriteAllText(Path.Combine(Folder, "mine.txt"), "user file");
        }
        public string Read(string rel) => File.ReadAllText(Path.Combine(Folder, rel));
        public void Dispose() { try { Directory.Delete(Folder, true); } catch (IOException) { } }
    }

    private static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }
        return ms.ToArray();
    }

    private static Release ReleaseFor(byte[] zip, string? sha = null) =>
        new(V("0.3.0"), "v0.3.0", "v0.3.0", "", "", null, "EDVektor-v0.3.0-win-x64.zip",
            "https://github.com/o/r/releases/download/v0.3.0/EDVektor-v0.3.0-win-x64.zip", zip.Length,
            sha ?? Convert.ToHexStringLower(SHA256.HashData(zip)));

    private static HttpClient Serving(byte[] bytes) =>
        new(new FakeHttp { Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) } });

    [Fact]
    public async Task An_update_replaces_the_files_keeps_the_rest_and_cleans_up_after_the_restart()
    {
        using var app = new TempApp();
        var zip = Zip(("EDVektor.exe", "new exe"), ("licenses/EDEXO.txt", "new licence"), ("THIRD-PARTY-NOTICES.md", "notices"));
        var installer = new UpdateInstaller(Serving(zip), app.Folder);
        Assert.True(installer.CanWriteAppFolder());

        double last = 0;
        var path = await installer.DownloadAsync(ReleaseFor(zip), new Progress<double>(p => last = p));
        installer.Swap(installer.Unpack(path));

        Assert.Equal("new exe", app.Read("EDVektor.exe"));
        Assert.Equal("old exe", app.Read("EDVektor.exe.old"));
        Assert.Equal("new licence", app.Read("licenses/EDEXO.txt"));
        Assert.Equal("notices", app.Read("THIRD-PARTY-NOTICES.md"));
        Assert.Equal("user file", app.Read("mine.txt"));

        // The restarted app tidies up.
        Assert.True(installer.CleanUp());
        Assert.False(File.Exists(Path.Combine(app.Folder, "EDVektor.exe.old")));
        Assert.False(File.Exists(Path.Combine(app.Folder, "licenses", "EDEXO.txt.old")));
        Assert.False(Directory.Exists(installer.WorkFolder));
        Assert.Equal("user file", app.Read("mine.txt"));
        Assert.False(installer.CleanUp());
    }

    [Fact]
    public async Task A_download_that_does_not_match_changes_nothing()
    {
        using var app = new TempApp();
        var zip = Zip(("EDVektor.exe", "new exe"));
        var installer = new UpdateInstaller(Serving(zip), app.Folder);
        await Assert.ThrowsAsync<UpdateException>(() => installer.DownloadAsync(ReleaseFor(zip, sha: new string('0', 64))));
        Assert.False(File.Exists(Path.Combine(installer.WorkFolder, "download.zip")));
        Assert.Equal("old exe", app.Read("EDVektor.exe"));

        var cut = new UpdateInstaller(Serving(zip[..10]), app.Folder);
        await Assert.ThrowsAsync<UpdateException>(() => cut.DownloadAsync(ReleaseFor(zip)));

        var http = new UpdateInstaller(Serving(zip), app.Folder);
        await Assert.ThrowsAsync<UpdateException>(() => http.DownloadAsync(ReleaseFor(zip) with { AssetUrl = "http://example.com/x.zip" }));
    }

    [Fact]
    public async Task A_zip_without_the_app_is_refused()
    {
        using var app = new TempApp();
        var zip = Zip(("readme.txt", "hello"));
        var installer = new UpdateInstaller(Serving(zip), app.Folder);
        var path = await installer.DownloadAsync(ReleaseFor(zip));
        Assert.Throws<UpdateException>(() => installer.Unpack(path));
        Assert.Equal("old exe", app.Read("EDVektor.exe"));
    }

    [Fact]
    public void A_swap_that_fails_half_way_puts_everything_back()
    {
        using var app = new TempApp();
        var installer = new UpdateInstaller(new HttpClient(new FakeHttp()), app.Folder);
        var staging = Path.Combine(installer.WorkFolder, "new");
        Directory.CreateDirectory(Path.Combine(staging, "licenses"));
        File.WriteAllText(Path.Combine(staging, "EDVektor.exe"), "new exe");
        File.WriteAllText(Path.Combine(staging, "licenses", "EDEXO.txt"), "new licence");
        // A folder where the new file should go: the move fails there.
        Directory.CreateDirectory(Path.Combine(staging, "mine.txt"));
        File.WriteAllText(Path.Combine(staging, "mine.txt", "x"), "x");
        File.Delete(Path.Combine(app.Folder, "mine.txt"));
        File.WriteAllText(Path.Combine(app.Folder, "mine.txt"), "blocks the folder");

        Assert.Throws<UpdateException>(() => installer.Swap(staging));
        Assert.Equal("old exe", app.Read("EDVektor.exe"));
        Assert.Equal("old licence", app.Read("licenses/EDEXO.txt"));
        Assert.False(File.Exists(Path.Combine(app.Folder, "EDVektor.exe.old")));
    }
}
