namespace EdVektor.Services;

/// <summary>
/// Where a client reports what it is doing, so the status bar can show it. The app passes one per
/// service (the status bar's channel). Every method may be called from any thread.
/// </summary>
public interface IServiceReporter
{
    /// <summary>The user's settings for the service changed: on, off or missing something.</summary>
    void Configured(ServiceState state);

    /// <summary>Set up and ready (or connected), nothing in flight.</summary>
    void Connected();

    /// <summary>Stopped (switched off, or gone).</summary>
    void Disconnected();

    /// <summary>A request went out (the out light blinks; nothing is counted yet).</summary>
    void RequestSent();

    /// <summary>The service accepted <paramref name="items"/> uploads (events, messages): counted as sent.</summary>
    void Uploaded(int items);

    /// <summary>The service turned down <paramref name="items"/> uploads for good (invalid, refused, outdated schema).
    /// <paramref name="reason"/> is what the service said, for the user; no secrets.</summary>
    void Rejected(int items, string reason);

    /// <summary>How many uploads are waiting to go out now.</summary>
    void Queued(int count);

    /// <summary>Data came in: <paramref name="messages"/> are counted as received (0 for a plain answer to an upload).</summary>
    void DataReceived(long bytes = 0, int messages = 1);

    /// <summary>The last attempt failed and will be tried again (network, busy server, rate limit, bad key).
    /// <paramref name="message"/> is shown to the user, so no secrets.</summary>
    void Failed(string message);

    /// <summary>
    /// The last request and the service's answer, word for word, for the user to look at in Connections when something
    /// goes wrong. Never pass a key or token. Optional: does nothing unless a reporter keeps it.
    /// </summary>
    void Exchange(string request, int status, string answer) { }

    /// <summary>A line for the service's log in Connections ("POST … · 12 events · HTTP 200 · EDSM 100 OK"). No secrets.
    /// Optional: does nothing unless a reporter keeps it.</summary>
    void Note(string text) { }
}

/// <summary>What a key or sign-in check found, in words for the user.</summary>
/// <param name="Ok">The service accepted the account.</param>
/// <param name="Message">"Connected as CMDR Jameson", "The API key was not accepted"...</param>
/// <param name="ProfileUrl">The commander's page on the service, when it says.</param>
public sealed record ConnectionCheck(bool Ok, string Message, string? ProfileUrl = null);

/// <summary>
/// One outside service. Clients are built on this and registered with <see cref="ServiceHub"/>; the hub
/// hands them the settings and the live journal.
/// </summary>
/// <remarks>
/// Rules every client follows:
/// <list type="bullet">
/// <item>Do nothing until <see cref="Configure"/> says the service is ready; stop when it is no longer.</item>
/// <item>Only live events are sent on. The history read at start-up never reaches a client.</item>
/// <item>Never block the caller: network work runs in the background.</item>
/// <item>Never log or show a key or token.</item>
/// </list>
/// </remarks>
public interface IServiceClient : IAsyncDisposable
{
    ServiceId Id { get; }

    /// <summary>At start and after every settings change. Must return quickly.</summary>
    void Configure(ServiceConfig config);

    /// <summary>New journal events while the game runs (never the history), parsed and with the game state.
    /// Called on the hub's worker thread, in journal order.</summary>
    void OnLiveEvents(IReadOnlyList<LiveEvent> events);

    /// <summary>Asks the service whether the key or sign-in works ("Check" in Connections).</summary>
    Task<ConnectionCheck> CheckAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// A client that can send what it missed while the app was closed (EDSM). After the journal history is read,
/// the hub replays every event after <see cref="ResumeAfter"/> to <see cref="OnCatchUp"/>.
/// </summary>
public interface ICatchUpClient
{
    /// <summary>The last event the service has; null for nothing to catch up.</summary>
    JournalMark? ResumeAfter { get; }

    /// <summary>The events after the mark, oldest first, with the game state as it was then. On the hub's worker thread.</summary>
    void OnCatchUp(IReadOnlyList<LiveEvent> events);
}
