using System.Text.Json;
using EdVektor.Services;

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

    /// <summary>How a section's own pages are shown: Bar, Heading, Switch or Side (see PageTabStyle).</summary>
    public string? PageTabStyle { get; set; }

    /// <summary>How a system's bodies are drawn: Strip, Rows or Orrery (the default; see SystemViewStyle).</summary>
    public string? SystemView { get; set; }

    /// <summary>A body worth this much in all (scan, mapping, exobiology) counts as high value. Null: the default.</summary>
    public long? HighValue { get; set; }

    /// <summary>Where the main window was, its size and whether it was maximised. Null: first start.</summary>
    public EdVektor.Services.Ui.WindowPlacement? Window { get; set; }

    /// <summary>The look (Settings › Themes), by key; used from the next start. Null: Vektor.</summary>
    public string? Theme { get; set; }

    /// <summary>The open page of each section that has pages (section id -> page key).</summary>
    public Dictionary<string, string> SectionPages { get; set; } = [];

    /// <summary>Connections: the outside services. Keys are sealed (DPAPI on Windows).</summary>
    public AccountSettings Accounts { get; set; } = new();

    /// <summary>The voice: KittenTTS or the Windows voice, which voice, speed and volume.</summary>
    public EdVektor.Voice.VoiceSettings Voice { get; set; } = new();

    /// <summary>The in-game overlays: on or off, and each one's place, size and opacity.</summary>
    public EdVektor.App.Overlays.OverlaySettings Overlays { get; set; } = new();

    /// <summary>Toasts and spoken alerts (System › Alerts).</summary>
    public EdVektor.Services.Alerts.AlertSettings Alerts { get; set; } = new();

    /// <summary>The accolade toast, its voice and sound (System › Alerts › Accolades).</summary>
    public EdVektor.Services.Accolades.AccoladeSettings Accolades { get; set; } = new();

    /// <summary>What makes a body notable (Settings › Notable bodies; the Notable bodies overlay).</summary>
    public EdVektor.Journal.NotableRules Notable { get; set; } = new();

    /// <summary>
    /// The signal groups that count as notable (Settings › Notable signals; the Notable signals overlay), by their
    /// <see cref="EdVektor.Journal.SignalCategory"/> name.
    /// </summary>
    public List<string> NotableSignals { get; set; } = [.. NotableSignalsOption.Defaults];

    /// <summary>What the app does by itself as the game's view changes (System › App Contextuals).</summary>
    public EdVektor.Services.Contextuals.ContextualSettings Contextuals { get; set; } = new EdVektor.Services.Contextuals.ContextualSettings().Normalize();

    /// <summary>Looking for new versions on GitHub, and the one you chose to skip (Settings › Updates).</summary>
    public EdVektor.Services.Updates.UpdateSettings Updates { get; set; } = new();

    /// <summary>The unsent bug report (Settings › Report a bug).</summary>
    public EdVektor.Services.Feedback.BugReportSettings BugReport { get; set; } = new();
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

    /// <summary>The folder settings.json is in (other files of the app's own sit next to it).</summary>
    public string Folder => Path.GetDirectoryName(Path.GetFullPath(_path))!;

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
            // Without DPAPI the API keys are only base64: keep the file to this user account.
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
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
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Json) ?? new AppSettings();
                settings.Accounts = (settings.Accounts ?? new AccountSettings()).Normalize();
                settings.SectionPages ??= [];
                settings.Voice = (settings.Voice ?? new EdVektor.Voice.VoiceSettings()).Normalize();
                settings.Overlays = (settings.Overlays ?? new EdVektor.App.Overlays.OverlaySettings()).Normalize();
                settings.Alerts = (settings.Alerts ?? new EdVektor.Services.Alerts.AlertSettings()).Normalize();
                settings.Accolades = (settings.Accolades ?? new EdVektor.Services.Accolades.AccoladeSettings()).Normalize();
                settings.Notable ??= new EdVektor.Journal.NotableRules();
                settings.NotableSignals ??= [.. NotableSignalsOption.Defaults];
                settings.Contextuals = (settings.Contextuals ?? new EdVektor.Services.Contextuals.ContextualSettings()).Normalize();
                settings.Updates = (settings.Updates ?? new EdVektor.Services.Updates.UpdateSettings()).Normalize();
                settings.BugReport = (settings.BugReport ?? new EdVektor.Services.Feedback.BugReportSettings()).Normalize();
                return settings;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine($"Could not read settings from {_path}, using defaults: {ex.Message}");
        }
        return new AppSettings();
    }
}
