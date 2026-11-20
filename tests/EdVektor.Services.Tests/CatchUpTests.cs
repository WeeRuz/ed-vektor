using System.Net;
using EdVektor.Services;
using EdVektor.Services.Eddn;
using EdVektor.Services.Edsm;

namespace EdVektor.Services.Tests;

public class CatchUpTests
{
    private sealed class Catcher(JournalMark? mark) : IServiceClient, ICatchUpClient
    {
        public ServiceId Id => ServiceId.Edsm;
        public JournalMark? ResumeAfter { get; } = mark;
        public List<LiveEvent> CaughtUp { get; } = [];
        public void OnCatchUp(IReadOnlyList<LiveEvent> events) => CaughtUp.AddRange(events);
        public void Configure(ServiceConfig config) { }
        public void OnLiveEvents(IReadOnlyList<LiveEvent> events) { }
        public Task<ConnectionCheck> CheckAsync(CancellationToken cancellationToken = default) => Task.FromResult(new ConnectionCheck(true, ""));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static readonly string[] Later =
    [
        """{"timestamp":"2026-11-20T10:05:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"StarPos":[0,0,0]}""",
        """{"timestamp":"2026-11-20T10:06:00Z","event":"Scan","BodyName":"Earth","BodyID":3,"StarSystem":"Sol","SystemAddress":10477373803}""",
    ];

    [Fact]
    public async Task Replays_what_came_after_the_mark_with_the_game_state()
    {
        var journal = new TestJournal();
        var history = journal.AddAll([.. TestJournal.Session, .. Later]);
        var location = history[2];
        var client = new Catcher(new JournalMark(location.File, location.Offset, location.Timestamp));
        await using var hub = new ServiceHub(ServiceConfig.Off(SoftwareIdentity.Create("1.0.0")), readLine: journal.Read, inline: true);
        hub.Register(client);
        hub.OnHistory(history);

        Assert.Equal(["FSDJump", "Scan"], client.CaughtUp.Select(e => e.Name));
        Assert.Equal("Jameson", client.CaughtUp[0].Context.Commander);
        Assert.Equal("Sol", client.CaughtUp[1].Context.SystemName);
        Assert.Equal(history[4].Offset, client.CaughtUp[1].Mark!.Offset);
    }

    [Fact]
    public async Task A_mark_by_time_works_when_the_file_is_unknown_and_nothing_after_it_is_sent()
    {
        var journal = new TestJournal();
        var history = journal.AddAll([.. TestJournal.Session, .. Later]);
        var byTime = new Catcher(new JournalMark(null, 0, DateTimeOffset.Parse("2026-11-20T10:05:30Z")));
        var upToDate = new Catcher(new JournalMark(history[^1].File, history[^1].Offset, history[^1].Timestamp));
        await using var hub = new ServiceHub(ServiceConfig.Off(SoftwareIdentity.Create("1.0.0")), readLine: journal.Read, inline: true);
        hub.Register(byTime);
        hub.OnHistory(history);
        Assert.Equal(["Scan"], byTime.CaughtUp.Select(e => e.Name));

        await using var hub2 = new ServiceHub(ServiceConfig.Off(SoftwareIdentity.Create("1.0.0")), readLine: journal.Read, inline: true);
        hub2.Register(upToDate);
        hub2.OnHistory(history);
        Assert.Empty(upToDate.CaughtUp);
    }

    private static ServiceConfig EdsmOn(bool on = true)
    {
        var a = new AccountSettings();
        a.Edsm.Sync = on;
        a.Edsm.CommanderName = "Jameson";
        a.Edsm.ApiKey = SecretBox.Seal("edsm-key");
        return ServiceConfig.From(a, SoftwareIdentity.Create("1.0.0"));
    }

    [Fact]
    public async Task Edsm_remembers_the_last_sent_event_across_runs()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var state = Path.Combine(dir.FullName, "edsm-sync.json");
            var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T10:04:00Z"));
            var http = new FakeHttp { Answer = r => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                r.RequestUri!.AbsolutePath.EndsWith("/discard") ? "[]" : """{"msgnum":100,"msg":"OK","events":[]}""") } };

            var journal = new TestJournal();
            var history = journal.AddAll([.. TestJournal.Session, .. Later]);
            var jump = history[3];

            await using (var client = new EdsmClient(new HttpClient(http), new TestReporter(), clock, autoStart: false, stateFile: state))
            {
                client.Configure(EdsmOn());
                // First time on: starts now, so the session before it is not sent.
                Assert.Equal(clock.Now, client.ResumeAfter!.Timestamp);

                var ev = TestJournal.Live(Later[0]) with { Mark = new JournalMark(jump.File, jump.Offset, jump.Timestamp) };
                client.OnLiveEvents([ev]);
                await client.FlushAsync();
                Assert.Equal(jump.Offset, client.Mark!.Offset);
            }

            // Next run: the saved place is where catch-up starts.
            await using (var client = new EdsmClient(new HttpClient(http), new TestReporter(), clock, autoStart: false, stateFile: state))
            {
                client.Configure(EdsmOn());
                Assert.Equal(jump.Offset, client.ResumeAfter!.Offset);
                await using var hub = new ServiceHub(EdsmOn(), readLine: journal.Read, inline: true);
                hub.Register(client);
                hub.OnHistory(history);
                Assert.Equal(1, client.PendingCount); // the Scan after the jump

                // Switching sync off forgets the place.
                client.Configure(EdsmOn(false));
                Assert.Null(client.Mark);
                Assert.False(File.Exists(state));
            }
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task Eddn_keeps_unsent_messages_until_the_next_run()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var state = Path.Combine(dir.FullName, "eddn-queue.json");
            var a = new AccountSettings();
            a.Eddn.Share = true;
            var config = ServiceConfig.From(a, SoftwareIdentity.Create("1.0.0"));
            var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T10:06:00Z"));
            var jump = TestJournal.Live(Later[0]);

            await using (var client = new EddnClient(new HttpClient(new FakeHttp()), new TestReporter(), clock, autoStart: false, stateFile: state, listener: _ => null))
            {
                client.Configure(config);
                client.OnLiveEvents([jump]);
            }
            Assert.True(File.Exists(state));

            var http = new FakeHttp();
            await using (var client = new EddnClient(new HttpClient(http), new TestReporter(), clock, autoStart: false, stateFile: state, listener: _ => null))
            {
                client.Configure(config);
                Assert.Equal(1, client.Queued);
                Assert.True(await client.SendNextAsync());
            }
            Assert.False(File.Exists(state));

            // Too old by the next run: dropped.
            await using (var client = new EddnClient(new HttpClient(new FakeHttp()), new TestReporter(), clock, autoStart: false, stateFile: state, listener: _ => null))
            {
                client.Configure(config);
                client.OnLiveEvents([jump]);
            }
            clock.Now += TimeSpan.FromDays(2);
            await using (var client = new EddnClient(new HttpClient(new FakeHttp()), new TestReporter(), clock, autoStart: false, stateFile: state, listener: _ => null))
                Assert.Equal(0, client.Queued);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
