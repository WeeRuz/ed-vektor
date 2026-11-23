namespace EdVektor.Services.Market;

/// <summary>A count of one schema's messages this run.</summary>
public sealed record SchemaCount(string Schema, long Received, long Used);

/// <summary>
/// Counts the live feed's messages this run (System › Market data): how many came, per schema, how many the price book
/// used, and how many arrived in the last minute. Thread-safe.
/// </summary>
public sealed class FeedCounter
{
    private readonly object _lock = new();
    private readonly Dictionary<string, (long Received, long Used)> _schemas = new(StringComparer.Ordinal);
    private readonly Queue<DateTimeOffset> _recent = new();
    private long _total, _used;
    private DateTimeOffset? _last;

    /// <param name="schema">Without the base URL, e.g. "commodity/3".</param>
    public void Count(string schema, bool used, DateTimeOffset? now = null)
    {
        var t = now ?? DateTimeOffset.UtcNow;
        var key = Short(schema);
        lock (_lock)
        {
            var (r, u) = _schemas.GetValueOrDefault(key);
            _schemas[key] = (r + 1, u + (used ? 1 : 0));
            _total++;
            if (used) _used++;
            _last = t;
            _recent.Enqueue(t);
            Expire(t);
        }
    }

    public long Total { get { lock (_lock) return _total; } }
    public long Used { get { lock (_lock) return _used; } }
    public DateTimeOffset? Last { get { lock (_lock) return _last; } }

    public int PerMinute(DateTimeOffset? now = null)
    {
        lock (_lock)
        {
            Expire(now ?? DateTimeOffset.UtcNow);
            return _recent.Count;
        }
    }

    /// <summary>Per schema, most messages first.</summary>
    public IReadOnlyList<SchemaCount> Schemas()
    {
        lock (_lock) return [.. _schemas.Select(kv => new SchemaCount(kv.Key, kv.Value.Received, kv.Value.Used)).OrderByDescending(s => s.Received)];
    }

    private void Expire(DateTimeOffset now)
    {
        while (_recent.Count > 0 && now - _recent.Peek() > TimeSpan.FromMinutes(1)) _recent.Dequeue();
    }

    /// <summary>"https://eddn.edcd.io/schemas/commodity/3" and "commodity/3/test" read as "commodity/3".</summary>
    private static string Short(string schema)
    {
        var s = schema;
        var i = s.IndexOf("/schemas/", StringComparison.Ordinal);
        if (i >= 0) s = s[(i + 9)..];
        return s.EndsWith("/test", StringComparison.Ordinal) ? s[..^5] : s;
    }
}
