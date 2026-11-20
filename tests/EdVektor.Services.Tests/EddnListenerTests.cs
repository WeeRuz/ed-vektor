using System.IO.Compression;
using System.Text;
using EdVektor.Services.Eddn;
using NetMQ;
using NetMQ.Sockets;

namespace EdVektor.Services.Tests;

public class EddnListenerTests
{
    private static byte[] Zlib(string json)
    {
        using var buffer = new MemoryStream();
        using (var z = new ZLibStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            z.Write(Encoding.UTF8.GetBytes(json));
        return buffer.ToArray();
    }

    [Fact]
    public async Task Reads_the_feed_and_skips_test_messages()
    {
        using var publisher = new PublisherSocket();
        var port = publisher.BindRandomPort("tcp://127.0.0.1");
        var reporter = new TestReporter();
        var seen = new List<string>();
        await using var listener = new EddnListener(reporter, $"tcp://127.0.0.1:{port}");
        listener.MessageReceived += (schema, _) => { lock (seen) seen.Add(schema); };

        var live = Zlib("""{"$schemaRef":"https://eddn.edcd.io/schemas/commodity/3","message":{}}""");
        var test = Zlib("""{"$schemaRef":"https://eddn.edcd.io/schemas/commodity/3/test","message":{}}""");
        // A SUB socket misses what is published before it has connected, so keep publishing until it hears.
        var until = DateTime.UtcNow.AddSeconds(10);
        while (listener.Count == 0 && DateTime.UtcNow < until)
        {
            publisher.SendFrame(test);
            publisher.SendFrame(live);
            await Task.Delay(50);
        }

        Assert.True(listener.Count > 0);
        Assert.True(listener.IsConnected);
        lock (seen) Assert.All(seen, s => Assert.Equal("commodity/3", s));
        Assert.True(reporter.Received >= 1);
        Assert.True(reporter.Connects >= 1);
    }
}
