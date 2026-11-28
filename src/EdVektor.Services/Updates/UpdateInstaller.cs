using System.IO.Compression;
using System.Security.Cryptography;

namespace EdVektor.Services.Updates;

/// <summary>
/// Puts a new release in place of the running app.
/// <para>
/// Windows will not let a running exe be overwritten or deleted, but it may be renamed. So each file of the app is
/// renamed to "&lt;name&gt;.old" and the new file put where it was; the running app goes on from its renamed exe
/// until it is restarted, and the next start deletes the .old files. If anything goes wrong half-way, every file is
/// put back as it was.
/// </para>
/// All the work happens in a folder beside the exe (<see cref="WorkFolderName"/>), on the same drive, so the moves
/// are renames and cannot leave half a file.
/// </summary>
public sealed class UpdateInstaller(HttpClient http, string appFolder, string exeName = UpdateInstaller.ExeName)
{
    public const string ExeName = "EDVektor.exe";
    public const string WorkFolderName = "EDVektor.update";
    private const string OldSuffix = ".old";
    private const string ManifestName = "old-files.txt";

    public string AppFolder { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appFolder));
    public string WorkFolder => Path.Combine(AppFolder, WorkFolderName);
    public string ExePath => Path.Combine(AppFolder, exeName);

    /// <summary>The app may write in its own folder (not so under Program Files without admin rights).</summary>
    public bool CanWriteAppFolder()
    {
        try
        {
            var probe = Path.Combine(AppFolder, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Downloads the release's zip into the work folder and checks its size and SHA-256.</summary>
    /// <returns>The zip's path.</returns>
    public async Task<string> DownloadAsync(Release release, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (release.AssetUrl is null || release.AssetName is null)
            throw new UpdateException("This release has no Windows zip.");
        if (!Uri.TryCreate(release.AssetUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new UpdateException("The download address is not https.");

        Directory.CreateDirectory(WorkFolder);
        var zip = Path.Combine(WorkFolder, "download.zip");
        var part = zip + ".part";
        try
        {
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new UpdateException($"The download failed: GitHub answered {(int)response.StatusCode}.");
            var total = response.Content.Headers.ContentLength ?? release.AssetSize;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    sha.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    if (total > 0) progress?.Report(Math.Min(1, (double)done / total));
                }
                if (release.AssetSize > 0 && done != release.AssetSize)
                    throw new UpdateException("The download was cut short. Try again.");
            }
            var hash = Convert.ToHexStringLower(sha.GetHashAndReset());
            if (release.Sha256 is { } expected && !string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException("The download does not match the release (wrong SHA-256). Nothing was changed.");
            File.Move(part, zip, overwrite: true);
            progress?.Report(1);
            return zip;
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateException($"The download failed: {ex.Message}");
        }
        finally
        {
            TryDelete(part);
        }
    }

    /// <summary>Unpacks the zip into the work folder and checks that it holds the app.</summary>
    /// <returns>The folder with the new files.</returns>
    public string Unpack(string zip)
    {
        var staging = Path.Combine(WorkFolder, "new");
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            // ExtractToDirectory refuses entries that would land outside the folder.
            ZipFile.ExtractToDirectory(zip, staging);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new UpdateException($"The zip could not be unpacked: {ex.Message}");
        }
        if (!File.Exists(Path.Combine(staging, exeName)))
            throw new UpdateException($"The zip does not hold {exeName}. Nothing was changed.");
        return staging;
    }

    /// <summary>
    /// Renames each file of the app that the new version replaces to .old and moves the new one in. On any failure
    /// everything is put back and an <see cref="UpdateException"/> thrown. Files of the app that the new version
    /// does not have are left alone.
    /// </summary>
    public void Swap(string staging)
    {
        var moved = new List<(string Target, string? Old)>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(staging, file);
                var target = Path.GetFullPath(Path.Combine(AppFolder, relative));
                if (!InAppFolder(target)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string? old = null;
                if (File.Exists(target))
                {
                    old = target + OldSuffix;
                    TryDelete(old);
                    File.Move(target, old);
                }
                moved.Add((target, old));
                File.Move(file, target);
            }
            File.WriteAllLines(Path.Combine(WorkFolder, ManifestName), moved.Where(m => m.Old is not null).Select(m => m.Old!));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            for (var i = moved.Count - 1; i >= 0; i--)
            {
                var (target, old) = moved[i];
                try
                {
                    if (File.Exists(target)) File.Delete(target);
                    if (old is not null && File.Exists(old)) File.Move(old, target);
                }
                catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
                {
                    // Keep putting back the rest; the .old file is still there to rename by hand.
                }
            }
            throw new UpdateException($"The new files could not be put in place, so the app was left as it was: {ex.Message}");
        }
    }

    /// <summary>
    /// After a restart: deletes the .old files and the work folder. The old app may still be closing, so a file in
    /// use is simply left for the next start.
    /// </summary>
    /// <returns>True when an update was finished off (there were .old files from one).</returns>
    public bool CleanUp()
    {
        var manifest = Path.Combine(WorkFolder, ManifestName);
        var finished = false;
        var left = new List<string>();
        try
        {
            if (File.Exists(manifest))
            {
                finished = true;
                foreach (var old in File.ReadAllLines(manifest))
                {
                    var full = Path.GetFullPath(old);
                    // Only .old files in the app's own folder.
                    if (!full.EndsWith(OldSuffix, StringComparison.OrdinalIgnoreCase)
                        || !InAppFolder(full)) continue;
                    if (!TryDelete(full)) left.Add(full);
                }
            }
            if (left.Count > 0)
            {
                File.WriteAllLines(manifest, left);
                return finished;
            }
            if (Directory.Exists(WorkFolder)) Directory.Delete(WorkFolder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Next start tries again.
        }
        return finished;
    }

    private bool InAppFolder(string path) =>
        path.StartsWith(AppFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static bool TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>An update that could not be done, with a message for the user. The app is as it was.</summary>
public sealed class UpdateException(string message) : Exception(message);
