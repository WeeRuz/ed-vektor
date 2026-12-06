using System.Text.Json.Nodes;
using EdVektor.Journal;
using EdVektor.Services;

namespace EdVektor.Services.Tests;

/// <summary>Journal lines for tests: entries whose JSON comes from memory instead of a file.</summary>
internal sealed class TestJournal
{
    private readonly Dictionary<JournalEntry, string> _lines = [];
    private long _offset;

    public const long Ross = 2871319274977;

    /// <summary>The folder the test entries live in, spelled the way this OS spells paths ("\\journals" on Windows).</summary>
    public static readonly string Folder = Path.Combine(Path.DirectorySeparatorChar.ToString(), "journals");

    public static readonly string[] Session =
    [
        """{"timestamp":"2026-11-20T10:00:00Z","event":"Fileheader","part":1,"language":"English/UK","Odyssey":true,"gameversion":"4.4.1.1","build":"r332841/r0 "}""",
        """{"timestamp":"2026-11-20T10:00:05Z","event":"LoadGame","FID":"F123","Commander":"Jameson","Horizons":true,"Odyssey":true,"Ship":"explorer_nx","ShipID":22,"gameversion":"4.4.1.1","build":"r332841/r0 "}""",
        """{"timestamp":"2026-11-20T10:00:09Z","event":"Location","Docked":false,"StarSystem":"Ross 775","SystemAddress":2871319274977,"StarPos":[110.65625,-201.375,152.84375],"Latitude":1.5,"Wanted":false,"Factions":[{"Name":"Ross Union","FactionState":"None","MyReputation":10.0,"HomeSystem":"Ross 775"}]}""",
    ];

    public JournalEntry Add(string line)
    {
        var o = (JsonObject)JsonNode.Parse(line)!;
        var entry = new JournalEntry(DateTimeOffset.Parse((string)o["timestamp"]!), (string)o["event"]!,
            Path.Combine(Folder, "Journal.2026-11-20T100000.01.log"), _offset++, line.Length, null);
        _lines[entry] = line;
        return entry;
    }

    public List<JournalEntry> AddAll(IEnumerable<string> lines) => lines.Select(Add).ToList();

    public string? Read(JournalEntry e) => _lines.GetValueOrDefault(e);

    /// <summary>The session above, then <paramref name="line"/>, as the live event a client would get.</summary>
    public static LiveEvent Live(string line, params string[] before)
    {
        var tracker = new GameContextTracker();
        foreach (var l in Session.Concat(before))
        {
            var o = (JsonObject)JsonNode.Parse(l)!;
            tracker.Apply((string)o["event"]!, o);
        }
        var data = (JsonObject)JsonNode.Parse(line)!;
        var ctx = tracker.Apply((string)data["event"]!, data);
        return new LiveEvent((string)data["event"]!, DateTimeOffset.Parse((string)data["timestamp"]!), data, ctx, Folder);
    }
}

/// <summary>Remembers what a service reported.</summary>
internal sealed class TestReporter : IServiceReporter
{
    public ServiceState? Last;
    public int Sent, Received, Connects, Disconnects, Uploads, Rejects, Queue;
    public List<string> Rejections { get; } = [];
    public List<string> Failures { get; } = [];
    public void Configured(ServiceState state) => Last = state;
    public void Connected() => Connects++;
    public void Disconnected() => Disconnects++;
    public void RequestSent() => Sent++;
    public void Uploaded(int items) => Uploads += items;
    public void Rejected(int items, string reason) { Rejects += items; Rejections.Add(reason); }
    public void Queued(int count) => Queue = count;
    public void DataReceived(long bytes = 0, int messages = 1) => Received++;
    public void Failed(string message) => Failures.Add(message);
    public (string Request, int Status, string Answer)? LastExchange;
    public void Exchange(string request, int status, string answer) => LastExchange = (request, status, answer);
    public List<string> Notes { get; } = [];
    public void Note(string text) => Notes.Add(text);
}

/// <summary>An HTTP handler that answers from a script and records the requests.</summary>
internal sealed class FakeHttp : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, byte[] Body)> Requests { get; } = [];
    public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        Requests.Add((request, body));
        return Answer(request);
    }
}

/// <summary>A clock the test moves.</summary>
internal sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
}
