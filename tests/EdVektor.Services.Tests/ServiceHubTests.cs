using EdVektor.Services;

namespace EdVektor.Services.Tests;

public class ServiceHubTests
{
    private sealed class Client(ServiceId id) : IServiceClient
    {
        public ServiceId Id { get; } = id;
        public int Configures;
        public List<LiveEvent> Live { get; } = [];
        public void Configure(ServiceConfig config) => Configures++;
        public void OnLiveEvents(IReadOnlyList<LiveEvent> events) => Live.AddRange(events);
        public Task<ConnectionCheck> CheckAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConnectionCheck(true, "Connected as CMDR Jameson"));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Reports_state_and_checks()
    {
        var sw = SoftwareIdentity.Create("1.0.0");
        var a = new AccountSettings();
        var edsm = new TestReporter();
        await using var hub = new ServiceHub(ServiceConfig.From(a, sw), new Dictionary<ServiceId, IServiceReporter> { [ServiceId.Edsm] = edsm }, inline: true);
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
    }

    [Fact]
    public async Task History_sets_the_state_and_only_live_events_reach_clients()
    {
        var journal = new TestJournal();
        await using var hub = new ServiceHub(ServiceConfig.Off(SoftwareIdentity.Create("1.0.0")), readLine: journal.Read, inline: true);
        var client = new Client(ServiceId.Edsm);
        hub.Register(client);

        // An older session, then the current one: the state comes from the current one.
        var history = journal.AddAll(
        [
            """{"timestamp":"2026-11-19T10:00:00Z","event":"Fileheader","gameversion":"4.3.0.0","build":"old "}""",
            """{"timestamp":"2026-11-19T10:00:05Z","event":"LoadGame","Commander":"Someone","Horizons":true}""",
            .. TestJournal.Session,
        ]);
        hub.OnHistory(history);
        Assert.Empty(client.Live);
        Assert.Equal("Jameson", hub.Context.Commander);
        Assert.Equal("Ross 775", hub.Context.SystemName);
        Assert.Equal("r332841/r0 ", hub.Context.GameBuild);

        hub.OnLiveEntries(journal.AddAll(
        [
            """{"timestamp":"2026-11-20T10:05:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"StarPos":[0,0,0]}""",
            """{"timestamp":"2026-11-20T10:05:01Z","event":"Music","MusicTrack":"Exploration"}""",
        ]));
        Assert.Equal(["FSDJump", "Music"], client.Live.Select(e => e.Name));
        Assert.Equal("Sol", client.Live[0].Context.SystemName);
        Assert.Equal(TestJournal.Folder, client.Live[0].Folder);
    }
}
