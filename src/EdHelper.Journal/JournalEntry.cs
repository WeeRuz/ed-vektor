namespace EdHelper.Journal;

/// <summary>
/// One line of a journal file. Only what every event has is kept in memory; the full JSON is
/// read back from the file on demand (<see cref="JournalFiles.ReadLine"/>), so years of history stay small.
/// </summary>
/// <param name="Timestamp">The event's "timestamp" (UTC).</param>
/// <param name="Event">The event's "event" name, e.g. "FSDJump".</param>
/// <param name="File">Full path of the journal file the line is in.</param>
/// <param name="Offset">Byte offset of the line in the file.</param>
/// <param name="Length">Length of the line in bytes, without the line break.</param>
/// <param name="Activity">A one-line description for the activity list, or null if the event is not shown there.</param>
public sealed record JournalEntry(
    DateTimeOffset Timestamp,
    string Event,
    string File,
    long Offset,
    int Length,
    string? Activity)
{
    public string FileName => Path.GetFileName(File);
}
