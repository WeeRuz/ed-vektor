using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdVektor.App.Services;

/// <summary>
/// Small JSON files in the app's data folder (%APPDATA%\EDVektor) that keep what you were doing between runs:
/// the route you fly, the plotter's question and answer. A missing or broken file just means "nothing saved".
/// </summary>
public static class SavedState
{
    private static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true, // the (x, y, z) positions are value tuples
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The folder; tests can point it elsewhere.</summary>
    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EDVektor");

    public static T? Load<T>(string name) where T : class
    {
        var path = Path.Combine(Folder, name);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Console.Error.WriteLine($"Could not read {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Writes <paramref name="value"/>, or removes the file when it is null.</summary>
    public static void Save<T>(string name, T? value) where T : class
    {
        var path = Path.Combine(Folder, name);
        try
        {
            if (value is null)
            {
                File.Delete(path);
                return;
            }
            Directory.CreateDirectory(Folder);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Console.Error.WriteLine($"Could not save {path}: {ex.Message}");
        }
    }
}
