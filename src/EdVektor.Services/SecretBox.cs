using System.Security.Cryptography;
using System.Text;

namespace EdVektor.Services;

/// <summary>
/// API keys and tokens at rest. On Windows they are encrypted with DPAPI for the current Windows user,
/// so a copied settings file is useless on another PC or user account. Other systems have no DPAPI: the
/// value is stored base64-encoded and the settings file is made readable by the user only.
/// </summary>
/// <remarks>
/// Stored form: <c>dpapi:&lt;base64&gt;</c> or <c>b64:&lt;base64&gt;</c>; an empty secret is an empty string.
/// A value that cannot be read back (another user's DPAPI blob, a damaged file) opens as empty, so the
/// service simply counts as not set up.
/// </remarks>
public static class SecretBox
{
    private const string DpapiPrefix = "dpapi:";
    private const string PlainPrefix = "b64:";

    /// <summary>Ties the blobs to this app: another program running as the same user cannot open them by accident.</summary>
    private static readonly byte[] Entropy = "ED Vektor secrets v1"u8.ToArray();

    /// <summary>True when secrets are encrypted on this system.</summary>
    public static bool Encrypts => OperatingSystem.IsWindows();

    /// <summary>How a saved key is kept, for the UI ("Saved, encrypted on this PC").</summary>
    public static string KeptText => Encrypts
        ? "encrypted on this PC for your Windows account"
        : "on this computer, readable only by your user account (not encrypted)";

    /// <summary>Encrypts a secret for the settings file. Whitespace around it is dropped; empty stays empty.</summary>
    public static string Seal(string? plain)
    {
        plain = plain?.Trim();
        if (string.IsNullOrEmpty(plain)) return "";
        var bytes = Encoding.UTF8.GetBytes(plain);
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return DpapiPrefix + Convert.ToBase64String(ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException)
            {
                // Fall through: better kept like on other systems than lost.
            }
        }
        return PlainPrefix + Convert.ToBase64String(bytes);
    }

    /// <summary>The secret behind a stored value, or an empty string if there is none or it cannot be read.</summary>
    public static string Open(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        try
        {
            if (stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
            {
                if (!OperatingSystem.IsWindows()) return "";
                var blob = Convert.FromBase64String(stored[DpapiPrefix.Length..]);
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser));
            }
            if (stored.StartsWith(PlainPrefix, StringComparison.Ordinal))
                return Encoding.UTF8.GetString(Convert.FromBase64String(stored[PlainPrefix.Length..]));
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
        }
        return "";
    }

    /// <summary>A stored value that holds a secret (it may still fail to open).</summary>
    public static bool HasValue(string? stored) => !string.IsNullOrEmpty(stored);

    /// <summary>For logs and tooltips: never the key itself.</summary>
    public static string Redact(string? secret) => string.IsNullOrEmpty(secret) ? "<empty>" : "<redacted>";

    /// <summary>"…a1b2": the last four characters, so the user can tell which key is saved.</summary>
    public static string Hint(string? secret)
    {
        if (string.IsNullOrEmpty(secret)) return "";
        return secret.Length <= 8 ? "…" : "…" + secret[^4..];
    }
}
