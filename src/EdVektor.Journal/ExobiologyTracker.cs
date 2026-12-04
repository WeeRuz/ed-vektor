using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>What became of an analysed species.</summary>
public enum BioStatus { Unsold, Sold, Lost }

/// <summary>A species you analysed (the third sample with the genetic sampler).</summary>
public sealed class BioRecord
{
    public required DateTimeOffset Timestamp { get; init; }
    public required string Genus { get; init; }
    public required string Species { get; init; }
    /// <summary>The colour, e.g. "Teal" (from "Fonticulua Campestris - Teal"); null when the journal has none.</summary>
    public string? Colour { get; init; }
    public required string System { get; init; }
    public required string Body { get; init; }
    /// <summary>Vista Genomics' base price (0 when the species is not in the table).</summary>
    public required long BaseValue { get; init; }
    /// <summary>Nobody had set foot on the body when it was scanned: five times the base value.</summary>
    public required bool FirstFootfall { get; init; }

    public BioStatus Status { get; internal set; }
    public DateTimeOffset? SoldAt { get; internal set; }
    public DateTimeOffset? LostAt { get; internal set; }
    /// <summary>What Vista Genomics paid, base and bonus (once sold).</summary>
    public long? PaidValue { get; internal set; }
    public long? PaidBonus { get; internal set; }

    /// <summary>What it pays (or paid): the sale when sold, otherwise the estimate.</summary>
    public long Payout => PaidValue is { } v ? v + (PaidBonus ?? 0) : BaseValue * (FirstFootfall ? ExobiologyTracker.FirstFootfallMultiplier : 1);
}

/// <summary>One species in a Vista Genomics sale.</summary>
public sealed record BioSale(DateTimeOffset Timestamp, string Genus, string Species, string? Colour, long Value, long Bonus);

/// <summary>One line of the codex: something you scanned that the codex records.</summary>
/// <param name="IsNew">New to your codex for the region (the game's IsNewEntry).</param>
/// <param name="Voucher">The codex voucher it paid (redeemed at Universal Cartographics), 0 if none.</param>
public sealed record CodexRecord(
    DateTimeOffset Timestamp,
    long EntryId,
    string Name,
    string SubCategory,
    string SubCategoryKey,
    string Category,
    string Region,
    string System,
    string? Body,
    bool IsNew,
    long Voucher);

/// <summary>
/// Follows exobiology through the journal: every species analysed, what Vista Genomics paid, what was lost when you
/// died, and every codex entry. Fed the whole history, oldest first, then live.
/// </summary>
public sealed class ExobiologyTracker
{
    /// <summary>Exobiology from a body nobody had set foot on sells for five times the base value.</summary>
    public const int FirstFootfallMultiplier = 5;

    /// <summary>The events the tracker reads.</summary>
    public static readonly HashSet<string> Events = new(StringComparer.Ordinal)
    {
        "Location", "FSDJump", "CarrierJump", "Scan", "ApproachBody", "Touchdown",
        "ScanOrganic", "SellOrganicData", "Died", "CodexEntry",
    };

    private readonly Dictionary<long, string> _systems = [];
    private readonly Dictionary<(long System, long Body), string> _bodyNames = [];
    private readonly Dictionary<(long System, long Body), bool> _footfalled = [];
    private string? _system;

    /// <summary>Every species analysed, oldest first.</summary>
    public List<BioRecord> Analysed { get; } = [];

    /// <summary>Every species sold, oldest first.</summary>
    public List<BioSale> Sales { get; } = [];

    /// <summary>Every codex entry, oldest first.</summary>
    public List<CodexRecord> Codex { get; } = [];

    /// <summary>Reads one event; true when something the pages show changed.</summary>
    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        switch (eventName)
        {
            case "Location" or "FSDJump" or "CarrierJump":
                _system = Str(e, "StarSystem") ?? _system;
                if (Long(e, "SystemAddress") is { } address && _system is not null) _systems[address] = _system;
                return false;
            case "Scan" or "ApproachBody" or "Touchdown":
                if (Long(e, "SystemAddress") is { } sa && Long(e, "BodyID") is { } bid)
                {
                    if (Str(e, "BodyName") is { } name) _bodyNames[(sa, bid)] = name;
                    if (Bool(e, "WasFootfalled") is { } ff) _footfalled[(sa, bid)] = ff;
                    if (Str(e, "StarSystem") is { } sys) _systems[sa] = sys;
                }
                return false;
            case "ScanOrganic":
                return Str(e, "ScanType") == "Analyse" && OnAnalyse(timestamp, e);
            case "SellOrganicData":
                return OnSale(timestamp, e);
            case "Died":
                var lost = false;
                foreach (var r in Analysed.Where(r => r.Status == BioStatus.Unsold))
                {
                    r.Status = BioStatus.Lost;
                    r.LostAt = timestamp;
                    lost = true;
                }
                return lost;
            case "CodexEntry":
                return OnCodex(timestamp, e);
        }
        return false;
    }

    private bool OnAnalyse(DateTimeOffset timestamp, JsonElement e)
    {
        var species = Str(e, "Species_Localised") ?? Symbol(Str(e, "Species"));
        if (species is null) return false;
        var sa = Long(e, "SystemAddress");
        var bid = Long(e, "Body");
        var system = sa is { } a && _systems.TryGetValue(a, out var s) ? s : _system ?? "";
        var body = sa is { } a2 && bid is { } b && _bodyNames.TryGetValue((a2, b), out var n) ? n : bid is { } b2 ? $"Body {b2}" : "";
        Analysed.Add(new BioRecord
        {
            Timestamp = timestamp,
            Genus = Str(e, "Genus_Localised") ?? Symbol(Str(e, "Genus")) ?? ExobiologyValue.GenusOf(species),
            Species = species,
            Colour = Colour(Str(e, "Variant_Localised")),
            System = system,
            Body = body,
            BaseValue = ExobiologyValue.Of(species) ?? 0,
            // The body's Scan said nobody had landed there (no Scan seen: no bonus).
            FirstFootfall = sa is { } a3 && bid is { } b3 && _footfalled.TryGetValue((a3, b3), out var footfalled) && !footfalled,
        });
        return true;
    }

    private bool OnSale(DateTimeOffset timestamp, JsonElement e)
    {
        if (!e.TryGetProperty("BioData", out var bio) || bio.ValueKind != JsonValueKind.Array) return false;
        foreach (var item in bio.EnumerateArray())
        {
            var species = Str(item, "Species_Localised") ?? Symbol(Str(item, "Species"));
            if (species is null) continue;
            var colour = Colour(Str(item, "Variant_Localised"));
            var sale = new BioSale(timestamp, Str(item, "Genus_Localised") ?? ExobiologyValue.GenusOf(species), species, colour,
                Long(item, "Value") ?? 0, Long(item, "Bonus") ?? 0);
            Sales.Add(sale);
            // The oldest unsold record of the species, the same colour first.
            var unsold = Analysed.Where(r => r.Status == BioStatus.Unsold && Same(r.Species, species)).ToList();
            var match = unsold.FirstOrDefault(r => Same(r.Colour, colour)) ?? unsold.FirstOrDefault();
            if (match is null) continue;
            match.Status = BioStatus.Sold;
            match.SoldAt = timestamp;
            match.PaidValue = sale.Value;
            match.PaidBonus = sale.Bonus;
        }
        return true;
    }

    // Species in your codex, by region: letters-only species name per letters-only region name.
    private readonly Dictionary<string, HashSet<string>> _codexSpecies = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the species (any colour) is in your codex for the region; the game counts codex entries per region.
    /// </summary>
    public bool InCodex(string species, string region) =>
        _codexSpecies.TryGetValue(Exo.ExoText.Letters(region), out var set) && set.Contains(Exo.ExoText.Letters(species));

    private bool OnCodex(DateTimeOffset timestamp, JsonElement e)
    {
        var name = Str(e, "Name_Localised") ?? Symbol(Str(e, "Name"));
        if (name is null) return false;
        var sa = Long(e, "SystemAddress");
        string? body = null;
        // Only surface finds (with a position) name their body: for stars and planets the game writes BodyID 0.
        if (e.TryGetProperty("Latitude", out _) && sa is { } a && Long(e, "BodyID") is { } bid) _bodyNames.TryGetValue((a, bid), out body);
        var region = Str(e, "Region_Localised") ?? "";
        if (region.Length > 0)
        {
            // "Stratum Tectonicas - Lime": the species is before the colour.
            var dash = name.IndexOf(" - ", StringComparison.Ordinal);
            var key = Exo.ExoText.Letters(region);
            if (!_codexSpecies.TryGetValue(key, out var set)) _codexSpecies[key] = set = new(StringComparer.Ordinal);
            set.Add(Exo.ExoText.Letters(dash > 0 ? name[..dash] : name));
        }
        Codex.Add(new CodexRecord(
            timestamp,
            Long(e, "EntryID") ?? 0,
            name,
            Str(e, "SubCategory_Localised") ?? Symbol(Str(e, "SubCategory")) ?? "",
            Str(e, "SubCategory") ?? "",
            Str(e, "Category_Localised") ?? Symbol(Str(e, "Category")) ?? "",
            Str(e, "Region_Localised") ?? "",
            Str(e, "System") ?? (sa is { } a2 && _systems.TryGetValue(a2, out var s) ? s : _system ?? ""),
            body,
            Bool(e, "IsNewEntry") == true,
            Long(e, "VoucherAmount") ?? 0));
        return true;
    }

    /// <summary>"Teal" from "Fonticulua Campestris - Teal".</summary>
    internal static string? Colour(string? variant)
    {
        if (variant is null) return null;
        var i = variant.LastIndexOf(" - ", StringComparison.Ordinal);
        return i < 0 ? null : variant[(i + 3)..].Trim() is { Length: > 0 } c ? c : null;
    }

    /// <summary>"$Codex_Ent_Stratum_07_Name;" when nothing better is given: not shown as it is.</summary>
    private static string? Symbol(string? s) => s is null || s.StartsWith('$') ? null : s;

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.TryGetInt64(out var l) ? l : (long)v.GetDouble()
            : null;

    private static bool? Bool(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
