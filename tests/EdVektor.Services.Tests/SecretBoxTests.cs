using EdVektor.Services;

namespace EdVektor.Services.Tests;

public class SecretBoxTests
{
    [Fact]
    public void Round_trips_and_trims()
    {
        var stored = SecretBox.Seal("  abc123def456  ");
        Assert.Equal("abc123def456", SecretBox.Open(stored));
        Assert.DoesNotContain("abc123def456", stored);
    }

    [Fact]
    public void Uses_dpapi_only_on_windows()
    {
        var stored = SecretBox.Seal("key");
        Assert.StartsWith(OperatingSystem.IsWindows() ? "dpapi:" : "b64:", stored);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_stays_empty(string? plain) => Assert.Equal("", SecretBox.Seal(plain));

    [Theory]
    [InlineData("dpapi:not base64!")]
    [InlineData("b64:@@@")]
    [InlineData("plain text key")]
    [InlineData(null)]
    public void Unreadable_values_open_as_empty(string? stored) => Assert.Equal("", SecretBox.Open(stored));

    [Fact]
    public void Hint_shows_only_the_end_of_long_keys()
    {
        Assert.Equal("…cdef", SecretBox.Hint("0123456789abcdef"));
        Assert.Equal("…", SecretBox.Hint("short"));
        Assert.Equal("", SecretBox.Hint(""));
    }
}
