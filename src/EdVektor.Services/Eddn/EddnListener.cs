using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using NetMQ;
using NetMQ.Sockets;

namespace EdVektor.Services.Eddn;

/// <summary>
/// The EDDN live feed: every commander's market, outfitting, shipyard and exploration data as it is shared.
/// A ZeroMQ SUB socket on the relay, subscribed to everything; each message is one zlib-compressed JSON object.
/// </summary>
/// <remarks>
/// Messages on /test schemas are ignored. When nothing arrives for 90 s (normal traffic is several a second)
/// the socket is dropped and opened again, waiting longer after each failure.
/// </remarks>
public sealed class EddnListener : IAsyncDisposable
{
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(90);

    private readonly string _endpoint;
    private readonly IServiceReporter _reporter;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _thread;
    private long _count;

    public EddnListener(IServiceReporter reporter, string endpoint = ServiceEndpoints.Eddn.Relay)
    {
        _endpoint = endpoint;
        _reporter = reporter;
        _thread = Task.Factory.StartNew(Run, TaskCreationOptions.LongRunning);
    }

    /// <summary>A message arrived (on the listener's thread). For the pages that use market data.</summary>
    public event Action<string, JsonObject>? MessageReceived;

    /// <summary>Messages received since start (test schemas not counted).</summary>
    public long Count => Interlocked.Read(ref _count);

    public bool IsConnected { get; private set; }

    private void Run()
    {
        var token = _stop.Token;
        var wait = TimeSpan.FromSeconds(5);
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var socket = new SubscriberSocket();
                socket.Options.ReceiveHighWatermark = 10_000;
                socket.Connect(_endpoint);
                socket.SubscribeToAnyTopic();
                var last = DateTimeOffset.UtcNow;
                while (!token.IsCancellationRequested)
                {
                    if (!socket.TryReceiveFrameBytes(TimeSpan.FromSeconds(1), out var frame))
                    {
                        if (DateTimeOffset.UtcNow - last > Silence)
                        {
                            Disconnected("No data from EDDN for 90 seconds; connecting again.");
                            break;
                        }
                        continue;
                    }
                    last = DateTimeOffset.UtcNow;
                    if (!IsConnected)
                    {
                        IsConnected = true;
                        wait = TimeSpan.FromSeconds(5);
                        _reporter.Connected();
                    }
                    Handle(frame);
                }
            }
            catch (Exception ex) when (ex is NetMQException or System.Net.Sockets.SocketException)
            {
                Disconnected("The EDDN feed failed: " + ex.Message);
            }
            if (token.WaitHandle.WaitOne(wait)) break;
            wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, TimeSpan.FromMinutes(5).Ticks));
        }
        IsConnected = false;
    }

    private void Handle(byte[] frame)
    {
        JsonObject? message;
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(frame), CompressionMode.Decompress);
            message = JsonNode.Parse(zlib) as JsonObject;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            return;
        }
        if (message?["$schemaRef"]?.GetValue<string>() is not { } schemaRef || schemaRef.EndsWith("/test", StringComparison.Ordinal)) return;
        Interlocked.Increment(ref _count);
        _reporter.DataReceived(frame.Length, 1);
        var schema = schemaRef.StartsWith(ServiceEndpoints.Eddn.SchemaBase, StringComparison.Ordinal)
            ? schemaRef[ServiceEndpoints.Eddn.SchemaBase.Length..]
            : schemaRef;
        try { MessageReceived?.Invoke(schema, message); }
        catch (Exception ex) { Console.Error.WriteLine($"EDDN feed: {ex}"); }
    }

    private void Disconnected(string why)
    {
        if (!IsConnected) return;
        IsConnected = false;
        _reporter.Failed(why);
    }

    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        try
        {
            await _thread.WaitAsync(TimeSpan.FromSeconds(3));
            _stop.Dispose();
        }
        catch (TimeoutException) { }  // still inside a receive: it sees the cancel within a second
    }
}
