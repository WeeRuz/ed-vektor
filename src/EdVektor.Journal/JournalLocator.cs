using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace EdVektor.Journal;

/// <summary>Finds the folder where Elite Dangerous writes its journal.</summary>
public static partial class JournalLocator
{
    private const string GameFolder = "Frontier Developments/Elite Dangerous";
    private const string ProtonUser = "steamapps/compatdata/359320/pfx/drive_c/users/steamuser/Saved Games";

    /// <summary>
    /// The folder the game uses by default on this computer: the one that exists and holds journals,
    /// else the first that exists, else the standard Windows location (even if missing).
    /// </summary>
    public static string DefaultFolder()
    {
        var candidates = Candidates().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return candidates.FirstOrDefault(JournalFiles.HasJournals)
            ?? candidates.FirstOrDefault(Directory.Exists)
            ?? candidates[0];
    }

    /// <summary>Possible journal folders, most likely first.</summary>
    public static IEnumerable<string> Candidates()
    {
        if (OperatingSystem.IsWindows())
        {
            if (SavedGamesFolder() is { } saved) yield return Path.GetFullPath(Path.Combine(saved, GameFolder));
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Path.GetFullPath(Path.Combine(profile, "Saved Games", GameFolder));
            yield break;
        }

        // Linux / macOS: the game runs in Steam's Proton prefix.
        foreach (var steam in SteamRoots())
        {
            foreach (var library in SteamLibraries(steam))
                yield return Path.Combine(library, ProtonUser, GameFolder);
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(home, ".local/share/Steam", ProtonUser, GameFolder);
    }

    private static IEnumerable<string> SteamRoots()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] roots =
        [
            Path.Combine(home, ".local/share/Steam"),
            Path.Combine(home, ".steam/steam"),
            Path.Combine(home, ".var/app/com.valvesoftware.Steam/.local/share/Steam"),
            Path.Combine(home, "Library/Application Support/Steam"),
        ];
        return roots.Where(Directory.Exists);
    }

    /// <summary>The Steam root itself plus every library listed in steamapps/libraryfolders.vdf.</summary>
    private static IEnumerable<string> SteamLibraries(string steamRoot)
    {
        yield return steamRoot;
        var vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        string text;
        try { text = File.ReadAllText(vdf); }
        catch (IOException) { yield break; }
        catch (UnauthorizedAccessException) { yield break; }
        foreach (Match m in VdfPath().Matches(text))
            yield return m.Groups[1].Value.Replace(@"\\", @"\");
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")]
    private static partial Regex VdfPath();

    // ---- Windows: the "Saved Games" known folder (it can be moved, so don't assume the profile) ----

    private static readonly Guid SavedGamesId = new("4C5C32FF-BB9D-43b0-B5B4-2D72E54EAAA4");

    private static string? SavedGamesFolder()
    {
        try
        {
            if (SHGetKnownFolderPath(SavedGamesId, 0, IntPtr.Zero, out var ptr) != 0) return null;
            try { return Marshal.PtrToStringUni(ptr); }
            finally { Marshal.FreeCoTaskMem(ptr); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);
}
