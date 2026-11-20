using System.Reflection;

namespace OverlayPrototype;

internal static class OverlayFiles
{
    /// <summary>
    /// Prefer the overlay folder in the source tree (so edits there show up live during development),
    /// fall back to the copy next to the executable.
    /// </summary>
    public static string FindOverlayDir()
    {
        var sourceDir = Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "OverlaySourceDir")?.Value;

        if (!string.IsNullOrEmpty(sourceDir) && Directory.Exists(sourceDir))
            return sourceDir;

        return Path.Combine(AppContext.BaseDirectory, "Overlays");
    }
}
