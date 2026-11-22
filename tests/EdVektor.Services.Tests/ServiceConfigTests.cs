using System.Text.Json;
using EdVektor.Services;

namespace EdVektor.Services.Tests;

public class ServiceConfigTests
{
    private static readonly SoftwareIdentity Release = SoftwareIdentity.Create("1.0.0");

    [Fact]
    public void Defaults_upload_nothing()
    {
        var config = ServiceConfig.From(new AccountSettings(), Release);
        Assert.False(config.AnyUpload);
        Assert.True(config.EddnListening);
        Assert.Equal(ServiceReadiness.Off, config.State(ServiceId.Inara).Readiness);
    }

    [Fact]
    public void Edsm_needs_name_and_key()
    {
        var a = new AccountSettings();
        a.Edsm.Sync = true;
        a.Edsm.CommanderName = "Jameson";
        Assert.Null(ServiceConfig.From(a, Release).EdsmSync);
        Assert.Equal(ServiceReadiness.NeedsSetup, ServiceConfig.From(a, Release).State(ServiceId.Edsm).Readiness);

        a.Edsm.ApiKey = SecretBox.Seal("secret-key");
        var config = ServiceConfig.From(a, Release);
        Assert.Equal(new EdsmCredentials("Jameson", "secret-key"), config.EdsmSync);
        Assert.True(config.IsReady(ServiceId.Edsm));
        Assert.True(config.AnyUpload);
    }

    [Fact]
    public void Inara_key_is_ignored_while_sync_is_off()
    {
        var a = new AccountSettings();
        a.Inara.ApiKey = SecretBox.Seal("inara-key");
        Assert.Null(ServiceConfig.From(a, Release).InaraSync);
        a.Inara.Sync = true;
        Assert.Equal(new InaraCredentials("inara-key", true), ServiceConfig.From(a, Release).InaraSync);
    }

    [Fact]
    public void Secrets_never_show_in_text()
    {
        Assert.DoesNotContain("s3cret", new EdsmCredentials("X", "s3cret").ToString());
        Assert.DoesNotContain("s3cret", new InaraCredentials("s3cret", false).ToString());
        var a = new AccountSettings();
        a.Inara.Sync = true;
        a.Inara.ApiKey = SecretBox.Seal("s3cret");
        Assert.DoesNotContain("s3cret", ServiceConfig.From(a, Release).ToString());
    }

    [Fact]
    public void Pause_stops_only_the_live_feed()
    {
        var a = new AccountSettings();
        a.Eddn.Share = true;
        a.Eddn.Paused = true;
        var config = ServiceConfig.From(a, Release);
        Assert.True(config.EddnSending);
        Assert.False(config.EddnListening);
        Assert.Equal("Sharing · live feed paused", config.State(ServiceId.Eddn).Text);
        a.Eddn.Share = false;
        Assert.Equal("Live feed paused", ServiceConfig.From(a, Release).State(ServiceId.Eddn).Text);
    }

    [Fact]
    public void Prerelease_builds_use_the_eddn_test_schemas()
    {
        Assert.True(ServiceConfig.From(new AccountSettings(), SoftwareIdentity.Create("0.2.0-dev")).EddnForceTest);
        Assert.False(ServiceConfig.From(new AccountSettings(), SoftwareIdentity.Create("0.2.0+abc123")).EddnForceTest);
        Assert.Equal("EDVektor/0.2.0", SoftwareIdentity.Create("0.2.0+abc123").UserAgent);
    }

    [Fact]
    public void Settings_json_round_trips_and_survives_nulls()
    {
        var a = new AccountSettings();
        a.Edsm.CommanderName = "Jameson";
        a.Edsm.ApiKey = SecretBox.Seal("k");
        var back = JsonSerializer.Deserialize<AccountSettings>(JsonSerializer.Serialize(a))!;
        Assert.Equal("Jameson", back.Edsm.CommanderName);
        Assert.Equal("k", SecretBox.Open(back.Edsm.ApiKey));

        var broken = JsonSerializer.Deserialize<AccountSettings>("""{ "Eddn": null, "Edsm": { "ApiKey": null } }""")!.Normalize();
        Assert.NotNull(broken.Eddn);
        Assert.Equal("", broken.Edsm.ApiKey);
        Assert.True(broken.Eddn.Receive);
    }
}
