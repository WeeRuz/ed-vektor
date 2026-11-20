using System.Text.Json;
using EdVektor.Journal;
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
        Assert.Equal(ServiceReadiness.Off, config.State(ServiceId.Capi).Readiness);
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
        Assert.DoesNotContain("s3cret", new CapiCredentials("id", "s3cret").ToString());
        var a = new AccountSettings();
        a.Inara.Sync = true;
        a.Inara.ApiKey = SecretBox.Seal("s3cret");
        Assert.DoesNotContain("s3cret", ServiceConfig.From(a, Release).ToString());
    }

    [Fact]
    public void Pause_stops_eddn_both_ways()
    {
        var a = new AccountSettings();
        a.Eddn.Share = true;
        a.Eddn.Paused = true;
        var config = ServiceConfig.From(a, Release);
        Assert.False(config.EddnSending);
        Assert.False(config.EddnListening);
        Assert.Equal("Paused", config.State(ServiceId.Eddn).Text);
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

public class ServiceHubTests
{
    private sealed class Reporter : IServiceReporter
    {
        public ServiceState? Last;
        public void Configured(ServiceState state) => Last = state;
        public void Connected() { }
        public void Disconnected() { }
        public void RequestSent() { }
        public void DataReceived(long bytes = 0, int messages = 1) { }
        public void Failed(string message) { }
    }

    private sealed class Client(ServiceId id) : IServiceClient
    {
        public ServiceId Id { get; } = id;
        public int Configures;
        public int Live;
        public void Configure(ServiceConfig config) => Configures++;
        public void OnLiveEntries(IReadOnlyList<JournalEntry> entries) => Live += entries.Count;
        public Task<ConnectionCheck> CheckAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConnectionCheck(true, "Connected as CMDR Jameson"));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Reports_state_and_feeds_clients()
    {
        var sw = SoftwareIdentity.Create("1.0.0");
        var a = new AccountSettings();
        var edsm = new Reporter();
        var hub = new ServiceHub(ServiceConfig.From(a, sw), new Dictionary<ServiceId, IServiceReporter> { [ServiceId.Edsm] = edsm });
        Assert.Equal("Lookups only, no sync", edsm.Last?.Text);

        var client = new Client(ServiceId.Edsm);
        hub.Register(client);
        Assert.Equal(1, client.Configures);
        Assert.Throws<InvalidOperationException>(() => hub.Register(new Client(ServiceId.Edsm)));

        a.Edsm.Sync = true;
        hub.Apply(ServiceConfig.From(a, sw));
        Assert.Equal(ServiceReadiness.NeedsSetup, edsm.Last?.Readiness);
        Assert.Equal(2, client.Configures);
        hub.Apply(ServiceConfig.From(a, sw));
        Assert.Equal(2, client.Configures);

        Assert.False((await hub.CheckAsync(ServiceId.Edsm)).Ok);
        a.Edsm.CommanderName = "Jameson";
        a.Edsm.ApiKey = SecretBox.Seal("key");
        hub.Apply(ServiceConfig.From(a, sw));
        Assert.True((await hub.CheckAsync(ServiceId.Edsm)).Ok);

        a.Inara.Sync = true;
        a.Inara.ApiKey = SecretBox.Seal("key");
        hub.Apply(ServiceConfig.From(a, sw));
        var noClient = await hub.CheckAsync(ServiceId.Inara);
        Assert.False(noClient.Ok);
        Assert.Contains("not built yet", noClient.Message);

        var entry = new JournalEntry(DateTimeOffset.Now, "FSDJump", "Journal.log", 0, 2, null);
        hub.OnLiveEntries([entry]);
        Assert.Equal(1, client.Live);
    }
}
