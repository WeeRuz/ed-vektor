using System.Text.Json;

namespace EdVektor.App.Services;

/// <summary>What the app remembers between runs.</summary>
public sealed class AppSettings
{
    /// <summary>Journal folder chosen by the user; null means "find it automatically".</summary>
    public string? JournalFolder { get; set; }

    /// <summary>The section that was open when the app closed.</summary>
    public string? LastSection { get; set; }

    /// <summary>Menu layout: Tabs, Rail or Dock (see MenuLayout).</summary>
    public string? MenuLayout { get; set; }

    /// <summary>Status bar placement: Bottom, Top, Side or Hidden (see StatusBarPlacement).</summary>
    public string? StatusBarPlacement { get; set; }
}

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON in the user's app data folder
/// (%APPDATA%\EDVektor on Windows, ~/.config/EDVektor on Linux).
/// Settings from the app's old name (EdHelper) are moved over on first start.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;

    public SettingsStore(string? path = null)
    {
        if (path is null)
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            path = Path.Combine(appData, "EDVektor", "settings.json");
            MigrateFrom(Path.Combine(appData, "EdHelper", "settings.json"), path);
        }
        _path = path;
        Current = Load();
    }

    public AppSettings Current { get; }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not save settings to {_path}: {ex.Message}");
        }
    }

    /// <summary>
    /// Copies settings saved under an older folder name to <paramref name="newPath"/>,
    /// unless settings already exist there. The old file is left in place.
    /// </summary>
    internal static void MigrateFrom(string oldPath, string newPath)
    {
        try
        {
            if (File.Exists(newPath) || !File.Exists(oldPath)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
            File.Copy(oldPath, newPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not move settings from {oldPath}: {ex.Message}");
        }
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Json) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine($"Could not read settings from {_path}, using defaults: {ex.Message}");
        }
        return new AppSettings();
    }
}
