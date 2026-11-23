using System.Diagnostics;
using System.Formats.Tar;
using ICSharpCode.SharpZipLib.BZip2;

namespace EdVektor.Voice;

public enum InstallPhase { Downloading, Unpacking, Done }

/// <summary>How far a download has come.</summary>
public readonly record struct InstallProgress(InstallPhase Phase, long Bytes, long Total, double BytesPerSecond)
{
    /// <summary>0 to 1 over the whole install: the download is the first 90 %, unpacking the last 10 %.</summary>
    public double Fraction => Phase switch
    {
        InstallPhase.Done => 1,
        InstallPhase.Downloading => Total > 0 ? 0.9 * Math.Clamp((double)Bytes / Total, 0, 1) : 0,
        _ => 0.9 + (Total > 0 ? 0.1 * Math.Clamp((double)Bytes / Total, 0, 1) : 0),
    };

    public TimeSpan? Remaining =>
        Phase == InstallPhase.Downloading && BytesPerSecond > 1 && Total > Bytes
            ? TimeSpan.FromSeconds((Total - Bytes) / BytesPerSecond) : null;
}

/// <summary>
/// Downloads a Kokoro model the first time it is wanted and unpacks it under the app's local data folder
/// (%LOCALAPPDATA%\EDVektor\voice on Windows). Nothing is bundled with the app. A broken-off download goes on
/// where it stopped the next time. Only the English parts of the archive are kept.
/// </summary>
public sealed class ModelInstaller
{
    private const string Marker = ".installed";
    private readonly HttpClient _http;

    internal TimeSpan StallTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public ModelInstaller(string? root = null, HttpClient? http = null)
    {
        Root = root ?? Path.Combine(DataFolder(), "EDVektor", "voice");
        _http = http ?? CreateClient();
    }

    public string Root { get; }

    /// <summary>
    /// %LOCALAPPDATA% (~/.local/share elsewhere): big files that need not follow a roaming profile. Created if missing,
    /// because .NET returns an empty path for a folder that does not exist, which would put the model in the current folder.
    /// </summary>
    private static string DataFolder()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        if (local.Length > 0) return local;
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create);
        return roaming.Length > 0 ? roaming : Path.GetTempPath();
    }

    public string FolderOf(KokoroModel model) => Path.Combine(Root, model.Id);

    public bool IsInstalled(KokoroModel model) => File.Exists(Path.Combine(FolderOf(model), Marker));

    /// <summary>Space the model takes on disk, or 0 when it is not installed.</summary>
    public long SizeOnDisk(KokoroModel model)
    {
        var dir = FolderOf(model);
        if (!Directory.Exists(dir)) return 0;
        try { return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
        catch (IOException) { return 0; }
    }

    /// <summary>Downloads and unpacks <paramref name="model"/>. Safe to call again after a failure or cancel.</summary>
    public async Task InstallAsync(KokoroModel model, IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        if (IsInstalled(model)) { progress?.Report(new(InstallPhase.Done, 0, 0, 0)); return; }
        Directory.CreateDirectory(Root);
        var archive = Path.Combine(Root, model.Id + ".tar.bz2.part");
        await DownloadAsync(model.Url, archive, model.DownloadBytes, progress, ct).ConfigureAwait(false);
        await Task.Run(() => Unpack(archive, model, progress, ct), ct).ConfigureAwait(false);
        File.Delete(archive);
        progress?.Report(new(InstallPhase.Done, 0, 0, 0));
    }

    /// <summary>Deletes the model and any half-finished download of it.</summary>
    public void Remove(KokoroModel model)
    {
        var dir = FolderOf(model);
        if (File.Exists(Path.Combine(dir, Marker))) File.Delete(Path.Combine(dir, Marker));
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        var part = Path.Combine(Root, model.Id + ".tar.bz2.part");
        if (File.Exists(part)) File.Delete(part);
    }

    private async Task DownloadAsync(string url, string path, long expected, IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        var have = File.Exists(path) ? new FileInfo(path).Length : 0;
        if (expected > 0 && have > expected) { File.Delete(path); have = 0; }
        if (expected > 0 && have == expected) return;

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (have > 0 && response.StatusCode != System.Net.HttpStatusCode.PartialContent)
            have = 0; // the server sent the whole file: start over
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentRange?.Length
                    ?? (response.Content.Headers.ContentLength is { } len ? len + have : expected);
        await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var file = new FileStream(path, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);

        var buffer = new byte[1 << 16];
        var clock = Stopwatch.StartNew();
        long startBytes = have, done = have;
        var lastReport = TimeSpan.Zero;
        double speed = 0;
        progress?.Report(new(InstallPhase.Downloading, done, total, 0));
        // No overall timeout (a slow line may need many minutes), but 30 s without a byte counts as broken off.
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        int read;
        while (true)
        {
            stall.CancelAfter(StallTimeout);
            try { read = await body.ReadAsync(buffer, stall.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new IOException("The download stalled. Try again to go on from where it stopped.");
            }
            if (read == 0) break;
            await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            done += read;
            var now = clock.Elapsed;
            if (now - lastReport < TimeSpan.FromMilliseconds(100)) continue;
            lastReport = now;
            speed = (done - startBytes) / Math.Max(now.TotalSeconds, 0.001);
            progress?.Report(new(InstallPhase.Downloading, done, total, speed));
        }
        progress?.Report(new(InstallPhase.Downloading, done, total, speed));
        if (expected > 0 && done != expected)
            throw new IOException($"The download stopped at {done:#,0} of {expected:#,0} bytes. Try again to go on from there.");
    }

    /// <summary>
    /// Kokoro: keeps the model, the voices, the tokens, the English lexicons, espeak-ng's data and the licence.
    /// Piper: the model and its settings, the tokens, espeak-ng's data and the model card (where its licence is).
    /// </summary>
    internal static bool Keep(string relative, KokoroModel model)
    {
        var name = relative.Replace('\\', '/');
        if (model.Kind == VoiceKind.Kitten)
            return name == model.ModelFile || name is "voices.bin" or "tokens.txt" or "LICENSE" or "README.md"
                   || name.StartsWith("espeak-ng-data/", StringComparison.Ordinal);
        if (model.Kind == VoiceKind.Piper)
            return name == model.ModelFile || name == model.ModelFile + ".json" || name is "tokens.txt" or "MODEL_CARD"
                   || name.StartsWith("espeak-ng-data/", StringComparison.Ordinal);
        return name == model.ModelFile || name is "voices.bin" or "tokens.txt" or "lexicon-us-en.txt" or "lexicon-gb-en.txt"
                   or "LICENSE" or "README.md"
               || name.StartsWith("espeak-ng-data/", StringComparison.Ordinal);
    }

    private void Unpack(string archive, KokoroModel model, IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        var target = FolderOf(model);
        var temp = target + ".unpack";
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);
        var tempFull = Path.GetFullPath(temp) + Path.DirectorySeparatorChar;

        using (var file = File.OpenRead(archive))
        using (var bz = new BZip2InputStream(file))
        using (var tar = new TarReader(bz))
        {
            var total = file.Length;
            var last = Stopwatch.StartNew();
            while (tar.GetNextEntry() is { } entry)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
                // The archive has one top folder ("kokoro-int8-multi-lang-v1_0/"): leave it out.
                var name = entry.Name.Replace('\\', '/').TrimStart('/');
                var slash = name.IndexOf('/');
                if (slash < 0) continue;
                var relative = name[(slash + 1)..];
                if (!Keep(relative, model)) continue;
                var dest = Path.GetFullPath(Path.Combine(temp, relative));
                if (!dest.StartsWith(tempFull, StringComparison.Ordinal)) continue; // no "../" out of the folder
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, overwrite: true);
                if (last.ElapsedMilliseconds > 100)
                {
                    last.Restart();
                    progress?.Report(new(InstallPhase.Unpacking, file.Position, total, 0));
                }
            }
        }

        string[] needed = model.Kind switch
        {
            VoiceKind.Piper => [model.ModelFile, "tokens.txt"],
            VoiceKind.Kitten => [model.ModelFile, "voices.bin", "tokens.txt"],
            _ => [model.ModelFile, "voices.bin", "tokens.txt", "lexicon-us-en.txt"],
        };
        foreach (var need in needed)
            if (!File.Exists(Path.Combine(temp, need)))
                throw new InvalidDataException($"The download has no {need}.");
        if (!Directory.Exists(Path.Combine(temp, "espeak-ng-data")))
            throw new InvalidDataException("The download has no espeak-ng-data.");

        if (Directory.Exists(target)) Directory.Delete(target, true);
        Directory.Move(temp, target);
        File.WriteAllText(Path.Combine(target, Marker), model.Url);
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("EDVektor");
        return http;
    }
}
