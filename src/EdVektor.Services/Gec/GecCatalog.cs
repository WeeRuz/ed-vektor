using System.Text.Json;

namespace EdVektor.Services.Gec;

/// <summary>A point of interest from EDAstro's Galactic Exploration Catalog (CC BY-NC-SA 3.0, by CMDR Orvidius and its contributors).</summary>
/// <param name="Id">GEC's id; the page is <see cref="Url"/>.</param>
/// <param name="Name">The POI's own name ("The Ammonia Lyceum").</param>
/// <param name="Type">Its category ("Sights and Scenery", "Nebulae"...).</param>
/// <param name="System">The system to plot to in the game.</param>
public sealed record GecPoi(int Id, string Name, string Type, string? Type2, string System, double X, double Y, double Z,
    string Summary, string Url, string? Region, bool Rare, double? Rating);

/// <summary>What the catalog holds now, and how it was got.</summary>
/// <param name="Fetched">When it was read from EDAstro (null: never).</param>
/// <param name="Error">Why the last fetch failed, when it did.</param>
public sealed record GecState(IReadOnlyList<GecPoi> Pois, DateTimeOffset? Fetched, string? Error)
{
    public static readonly GecState Empty = new([], null, null);
}

/// <summary>
/// EDAstro's Galactic Exploration Catalog, read from its JSON API (edastro.com/gec/json/all) at most once a week, and
/// kept in a file so the map has it offline and when EDAstro is down. The data is not bundled with the app.
/// </summary>
public sealed class GecCatalog(HttpClient http, string cacheFile, TimeProvider? time = null)
{
    public const string AllUrl = "https://edastro.com/gec/json/all";
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions CacheJson = new() { WriteIndented = false };

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The catalog: from the file, refreshed from EDAstro when it is older than a week (or <paramref name="force"/>).</summary>
    public async Task<GecState> LoadAsync(bool force = false, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var cached = ReadCache();
            var now = _time.GetUtcNow();
            if (!force && cached.Fetched is { } at && now - at < MaxAge && cached.Pois.Count > 0) return cached;
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(Timeout);
                var json = await http.GetStringAsync(AllUrl, cts.Token).ConfigureAwait(false);
                var pois = Parse(json);
                if (pois.Count == 0) return cached with { Error = "EDAstro answered with no points of interest" };
                var fresh = new GecState(pois, now, null);
                WriteCache(fresh);
                return fresh;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
            {
                var why = ex is HttpRequestException { StatusCode: { } code } ? $"EDAstro answered {(int)code}"
                    : ex is JsonException ? "EDAstro's answer could not be read"
                    : ex is HttpRequestException ? "EDAstro could not be reached"
                    : "EDAstro did not answer in time";
                return cached with { Error = why };
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Reads the API's array of POIs (EDSM's GMP format). Entries without a name or coordinates are left out.</summary>
    public static List<GecPoi> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<GecPoi>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            var name = Str(e, "name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (!e.TryGetProperty("coordinates", out var c) || c.ValueKind != JsonValueKind.Array || c.GetArrayLength() < 3) continue;
            if (!Num(c[0], out var x) || !Num(c[1], out var y) || !Num(c[2], out var z)) continue;
            var id = e.TryGetProperty("id", out var i) && i.TryGetInt32(out var iv) ? iv : 0;
            list.Add(new GecPoi(
                id,
                name.Trim(),
                Str(e, "type") is { Length: > 0 } t ? t : "Other",
                Str(e, "type2") is { Length: > 0 } t2 ? t2 : null,
                Str(e, "galMapSearch") is { Length: > 0 } sys ? sys : name.Trim(),
                x, y, z,
                Str(e, "summary")?.Trim() ?? "",
                Str(e, "poiUrl") is { Length: > 0 } url ? url : $"https://edastro.com/gec/view/{id}",
                Str(e, "region"),
                e.TryGetProperty("rare", out var r) && r.ValueKind == JsonValueKind.True,
                e.TryGetProperty("rating", out var rt) && Num(rt, out var rv) ? rv : null));
        }
        return list;
    }

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Num(JsonElement e, out double v)
    {
        v = 0;
        return e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out v)
            || e.ValueKind == JsonValueKind.String && double.TryParse(e.GetString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out v);
    }

    private sealed record CacheFile(DateTimeOffset Fetched, List<GecPoi> Pois);

    private GecState ReadCache()
    {
        try
        {
            if (!File.Exists(cacheFile)) return GecState.Empty;
            var c = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(cacheFile), CacheJson);
            return c is null ? GecState.Empty : new GecState(c.Pois ?? [], c.Fetched, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return GecState.Empty;
        }
    }

    private void WriteCache(GecState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
            var tmp = cacheFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new CacheFile(state.Fetched!.Value, [.. state.Pois]), CacheJson));
            File.Move(tmp, cacheFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not save {cacheFile}: {ex.Message}");
        }
    }
}
