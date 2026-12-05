namespace EdVektor.Journal;

/// <summary>
/// What the To-do list (and its overlay) counts as left to do on a body, chosen in Settings › To-do. Mapping and
/// biology are on from the start; the other signals on a body are for those who want to go and see them.
/// </summary>
public sealed class TodoRules
{
    /// <summary>Planets not mapped yet.</summary>
    public bool Map { get; set; } = true;

    /// <summary>Biological signals not sampled yet.</summary>
    public bool Biology { get; set; } = true;

    /// <summary>Geological signals (volcanic sites): left until you have landed on the body.</summary>
    public bool Geology { get; set; }

    /// <summary>Human signals (settlements, crash sites…): left until you have landed on the body.</summary>
    public bool Human { get; set; }

    /// <summary>Thargoid signals: left until you have landed on the body.</summary>
    public bool Thargoid { get; set; }

    /// <summary>Guardian signals: left until you have landed on the body.</summary>
    public bool Guardian { get; set; }

    /// <summary>Other signals on a body: left until you have landed on it.</summary>
    public bool Other { get; set; }

    /// <summary>The signal types on a body that the journal names, in the order they are listed.</summary>
    public static readonly IReadOnlyList<string> SignalTypes = ["Geological", "Human", "Thargoid", "Guardian", "Other"];

    /// <summary>Whether signals of <paramref name="type"/> ("Geological", "Human"…) are on the list.</summary>
    public bool Wants(string type) => type switch
    {
        "Biological" => Biology,
        "Geological" => Geology,
        "Human" => Human,
        "Thargoid" => Thargoid,
        "Guardian" => Guardian,
        _ => Other,
    };

    /// <summary>
    /// The signals on <paramref name="b"/> other than biology still to go and see: those wanted, until you have landed
    /// on the body (the journal does not say when a geological site or a crash site has been visited).
    /// </summary>
    public IReadOnlyList<BodySignal> SignalsLeft(ScannedBody b) =>
        b.Landed ? [] : [.. b.Signals.Where(s => s.Type != "Biological" && s.Count > 0 && Wants(s.Type))];

    /// <summary>The planet still has to be mapped.</summary>
    public bool MapLeft(ScannedBody b) => Map && b.IsPlanet && !b.Mapped;

    /// <summary>Species on it still to sample.</summary>
    public bool BiologyLeft(ScannedBody b) => Biology && b.BioSignals > 0 && b.Organics.Values.Count(o => o.Stage >= 3) < b.BioSignals;

    /// <summary>Something is left to do on <paramref name="b"/> (it has been scanned).</summary>
    public bool HasWork(ScannedBody b) => b.IsScanned && (MapLeft(b) || BiologyLeft(b) || SignalsLeft(b).Count > 0);
}
