using System.Runtime.Versioning;
using System.Speech.Synthesis;

namespace EdVektor.Voice;

/// <summary>
/// The voices Windows comes with (SAPI). They need no download, so they speak until Kokoro is downloaded,
/// and whenever Kokoro cannot start. Elsewhere than Windows there are none.
/// </summary>
public static class WindowsVoice
{
    public static bool IsAvailable => OperatingSystem.IsWindows();

    /// <summary>Names of the installed voices ("Microsoft Zira Desktop"), English first.</summary>
    public static IReadOnlyList<string> Installed()
    {
        if (!OperatingSystem.IsWindows()) return [];
        try { return InstalledOnWindows(); }
        catch (Exception ex) when (ex is PlatformNotSupportedException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return [];
        }
    }

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<string> InstalledOnWindows()
    {
        using var synth = new SpeechSynthesizer();
        return synth.GetInstalledVoices()
            .Where(v => v.Enabled)
            .Select(v => v.VoiceInfo)
            .OrderByDescending(v => v.Culture.TwoLetterISOLanguageName == "en")
            .ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .Select(v => v.Name)
            .ToList();
    }

    /// <summary>
    /// Speaks into a WAV in memory. <paramref name="voice"/> null: Windows' default voice.
    /// <paramref name="speed"/> 1 is normal (0.5 to 2).
    /// </summary>
    public static byte[] Synthesize(string text, string? voice, double speed)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The Windows voice is only on Windows.");
        return SynthesizeOnWindows(text, voice, speed);
    }

    [SupportedOSPlatform("windows")]
    private static byte[] SynthesizeOnWindows(string text, string? voice, double speed)
    {
        using var synth = new SpeechSynthesizer();
        if (!string.IsNullOrEmpty(voice))
        {
            try { synth.SelectVoice(voice); }
            catch (ArgumentException) { } // uninstalled since: the default voice speaks
        }
        // SAPI's rate runs from -10 to 10; about 10 steps per doubling.
        synth.Rate = (int)Math.Clamp(Math.Round(Math.Log2(Math.Clamp(speed, 0.5, 2)) * 10), -10, 10);
        using var ms = new MemoryStream();
        synth.SetOutputToWaveStream(ms);
        synth.Speak(text);
        synth.SetOutputToNull();
        return ms.ToArray();
    }
}
