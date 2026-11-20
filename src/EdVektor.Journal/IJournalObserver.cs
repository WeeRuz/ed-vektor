using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>
/// Follows the game's state from the journal while it is read. The reader parses the full JSON only
/// for the events an observer <see cref="Wants"/>, so watching a few events stays cheap.
/// </summary>
/// <remarks>Called on the reader's thread, one line at a time, oldest first.</remarks>
public interface IJournalObserver
{
    bool Wants(string eventName);

    /// <param name="data">The event's JSON; only valid during the call.</param>
    void Observe(string eventName, DateTimeOffset timestamp, JsonElement data);
}
