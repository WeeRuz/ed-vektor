using EdVektor.Journal;

namespace EdVektor.Services.Boxels;

/// <summary>
/// One boxel being flown through, a batch of system numbers at a time, with its own place. Saved between runs, with
/// the last lookup of Spansh and EDSM.
/// </summary>
public sealed class BoxelWork
{
    /// <summary>The most systems one batch (one route) holds.</summary>
    public const int MaxBatch = 2000;
    /// <summary>The batch a boxel starts with.</summary>
    public const int DefaultBatch = 200;

    /// <summary>"Dryeia Prao DB-U d4" (what is saved).</summary>
    public string Name { get; set; } = "";
    /// <summary>The first system number of the batch, and how many systems it holds.</summary>
    public int Start { get; set; }
    public int Batch { get; set; } = DefaultBatch;
    /// <summary>How many systems the boxel holds at least (0: not known). Only ever raised, by lookups and the game.</summary>
    public int Size { get; set; }
    /// <summary>Leave the fully scanned systems out of the route.</summary>
    public bool SkipScanned { get; set; }
    /// <summary>The numbers of the batch last sent to Navigation.</summary>
    public int[]? LastSent { get; set; }
    /// <summary>The highest number the game showed to exist, when that grew the boxel.</summary>
    public int? LastFound { get; set; }
    /// <summary>Find end: the probe searched for, and the highest number known not to exist (null: none yet).</summary>
    public int Probe { get; set; }
    public int? Missing { get; set; }
    /// <summary>Never looked up: the first lookup sets the batch and the size.</summary>
    public bool Fresh { get; set; } = true;
    /// <summary>The last lookup (null: none yet).</summary>
    public BoxelKnown? Known { get; set; }

    public BoxelName? Boxel => BoxelName.Parse(Name);

    public static BoxelWork New(BoxelName boxel) => new() { Name = boxel.Label };

    /// <summary>Cleans up what was read from a file.</summary>
    public void Clamp()
    {
        Start = Math.Clamp(Start, 0, BoxelLookup.MaxIndex);
        Batch = Math.Clamp(Batch, 1, MaxBatch);
        Size = Math.Clamp(Size, 0, BoxelLookup.MaxIndex);
    }

    /// <summary>A system of the boxel is known to exist: the boxel reaches at least that far (and every number below).</summary>
    /// <returns>True when the size grew.</returns>
    public bool Grow(int? found)
    {
        if (found is not { } i || i < Size) return false;
        Size = Math.Min(BoxelLookup.MaxIndex, i + 1);
        LastFound = i;
        if (Missing is { } m && m <= i) Missing = null;
        return true;
    }

    /// <summary>
    /// Takes in a lookup. The first one of a new boxel sets its batch and size; later ones keep the place and only
    /// ever raise the size.
    /// </summary>
    public void LookupDone(BoxelKnown known)
    {
        var guess = known.SizeGuess;
        if (Fresh)
        {
            // Nobody has logged anything: one system (number 0) to probe, not a batch of made-up numbers.
            var nothing = known.NothingLogged;
            Start = 0;
            Batch = nothing ? 1 : DefaultBatchFor(known);
            LastSent = null;
            Size = Math.Max(Size, nothing ? 1 : guess);
            Fresh = false;
        }
        else
        {
            Size = Math.Max(Size, guess);
        }
        Known = known;
    }

    /// <summary>Another page of Spansh's list came in.</summary>
    public void MoreLoaded() => Size = Math.Max(Size, Known?.SizeGuess ?? 0);

    /// <summary>
    /// The batch a new boxel starts with: when every logged system is loaded, the whole boxel (up to a route's most);
    /// otherwise the usual batch, or less when the highest logged number is lower.
    /// </summary>
    public static int DefaultBatchFor(BoxelKnown known) => known.HighestLogged switch
    {
        { } h when known.Complete => Math.Clamp(h + 1, 1, MaxBatch),
        { } h => Math.Clamp(h + 1, 1, DefaultBatch),
        _ => DefaultBatch,
    };

    /// <summary>The end of the batch (exclusive): the batch, stopped at the size when it is known.</summary>
    public int End
    {
        get
        {
            var end = (int)Math.Min((long)Start + Batch, BoxelLookup.MaxIndex + 1L);
            return Size > 0 ? Math.Min(end, Size) : end;
        }
    }

    public bool AtEnd => Size > 0 && Start + Batch >= Size;

    public void Previous() => Start = Math.Max(0, Start - Batch);

    public void Next()
    {
        if (!AtEnd) Start = Math.Min(BoxelLookup.MaxIndex, Start + Batch);
    }

    /// <summary>How many numbers below the size are visited, and the lowest that is not (null: all are, or no size).</summary>
    public (int Visited, int? FirstUnvisited) Progress(IReadOnlySet<int> visited)
    {
        if (Size == 0) return (visited.Count, null);
        var seen = visited.Count(i => i < Size);
        for (var i = 0; i < Size; i++)
            if (!visited.Contains(i)) return (seen, i);
        return (seen, null);
    }

    // ---- Find end ----

    /// <summary>The number to look for next in the galaxy map: past the known end, halving towards a known gap.</summary>
    public int NextProbe => Missing is { } m && m > Size ? Size + (m - Size) / 2 : Size + Math.Max(10, Size / 2);

    /// <summary>The probe is not in the galaxy map: the end is lower.</summary>
    public void ProbeMissing(int probe)
    {
        if (probe < Size) return; // the game has shown it exists
        Missing = Missing is { } m ? Math.Min(m, probe) : probe;
        Probe = NextProbe;
    }

    /// <summary>The probe is in the galaxy map: the boxel reaches that far.</summary>
    public void ProbeFound(int probe)
    {
        Grow(probe);
        Probe = NextProbe;
    }

    /// <summary>Find end is done: the number past the end is known not to exist.</summary>
    public bool EndFound => Size > 0 && Missing == Size;
}
