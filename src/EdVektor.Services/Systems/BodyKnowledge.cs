namespace EdVektor.Services.Systems;

/// <summary>
/// How many bodies a system has, by every source that has counted: your own discovery scan (the honk), what you have
/// scanned, EDSM's total and Spansh's count. EDSM lacks bodies when it lists fewer than the most anyone knows of;
/// likewise Spansh. Pure functions, so the pages, the overlays and the alerts all agree.
/// </summary>
public static class BodyKnowledge
{
    /// <summary>
    /// The most bodies any source says the system has, or null when none says. <paramref name="honk"/>: the discovery
    /// scan's count; <paramref name="scanned"/>: bodies you have scanned (a floor when you have not honked).
    /// </summary>
    public static int? MostBodies(int? honk, int scanned, EdsmSystem? edsm, SpanshSystem? spansh)
    {
        int? most = null;
        foreach (var n in new[] { honk, scanned > 0 ? scanned : (int?)null, edsm?.BodyCount, spansh?.BodyCount })
            if (n is { } v && (most is null || v > most)) most = v;
        return most;
    }

    /// <summary>EDSM does not have the system, lists no bodies, or lists fewer than the most anyone knows of.</summary>
    public static bool EdsmLacks(EdsmSystem? edsm, int? most) => edsm switch
    {
        null => false,
        { Known: false } or { Bodies: 0 } => true,
        { Bodies: var n } => most is { } total && n < total,
    };

    /// <summary>Spansh does not have the system, counts no bodies, or counts fewer than the most anyone knows of.</summary>
    public static bool SpanshLacks(SpanshSystem? spansh, int? most) => spansh switch
    {
        null => false,
        { Known: false } or { BodyCount: null or 0 } => true,
        { BodyCount: var n } => most is { } total && n < total,
    };

    /// <summary>How many bodies EDSM lacks against <paramref name="most"/>; null when EDSM has not answered or nothing is known.</summary>
    public static int? EdsmMissing(EdsmSystem? edsm, int? most) =>
        edsm is null || most is not { } total ? null : Math.Max(0, total - (edsm.Known ? edsm.Bodies : 0));

    /// <summary>How many bodies Spansh lacks against <paramref name="most"/>; null when Spansh has not answered or nothing is known.</summary>
    public static int? SpanshMissing(SpanshSystem? spansh, int? most) =>
        spansh is null || most is not { } total ? null : Math.Max(0, total - (spansh.Known ? spansh.BodyCount ?? 0 : 0));

    /// <summary>Spansh counts more bodies than EDSM lists (both have answered, Spansh knows the system).</summary>
    public static bool SpanshKnowsMore(EdsmSystem? edsm, SpanshSystem? spansh) =>
        edsm is not null && spansh is { Known: true, BodyCount: > 0 } && spansh.BodyCount > (edsm.Known ? edsm.Bodies : 0);

    /// <summary>EDSM lists bodies that Spansh does not have (Spansh knows the system but counts fewer, or none): your scans would reach Spansh through EDDN.</summary>
    public static bool EdsmKnowsMore(EdsmSystem? edsm, SpanshSystem? spansh) =>
        edsm is { Known: true, Bodies: > 0 } && spansh is { Known: true } && edsm.Bodies > (spansh.BodyCount ?? 0);
}
