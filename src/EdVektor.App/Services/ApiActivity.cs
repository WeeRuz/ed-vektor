using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.ViewModels;
using EdVektor.Services;

namespace EdVektor.App.Services;

public enum ApiState
{
    /// <summary>Not built or not turned on yet.</summary>
    Off,
    /// <summary>Connected (or ready), nothing in flight.</summary>
    Idle,
    /// <summary>A request or a stream is running right now.</summary>
    Busy,
    /// <summary>Paused by the user.</summary>
    Paused,
    /// <summary>The last attempt failed.</summary>
    Error,
}

public enum ActivityKind
{
    /// <summary>The service took uploads.</summary>
    Accepted,
    /// <summary>The service turned uploads down for good.</summary>
    Refused,
    /// <summary>Something failed and will be tried again.</summary>
    Error,
    /// <summary>Connected, stopped, paused...</summary>
    Info,
}

/// <summary>One line of a service's recent activity (Connections shows them).</summary>
public sealed class ActivityEntry(DateTimeOffset time, ActivityKind kind, string text, int count) : ObservableObject
{
    private DateTimeOffset _time = time;
    private int _count = count;

    public ActivityKind Kind { get; } = kind;
    public string Text { get; } = text;

    public DateTimeOffset Time { get => _time; set { if (Set(ref _time, value)) OnPropertyChanged(nameof(TimeText)); } }
    public int Count { get => _count; set { if (Set(ref _count, value)) OnPropertyChanged(nameof(Line)); } }

    public string TimeText => Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>"12 accepted" for runs of uploads, otherwise the text.</summary>
    public string Line => Kind == ActivityKind.Accepted ? $"{Count:#,0} accepted{(Text.Length > 0 ? " · " + Text : "")}" : Text;

    public bool IsAccepted => Kind == ActivityKind.Accepted;
    public bool IsRefused => Kind == ActivityKind.Refused;
    public bool IsError => Kind == ActivityKind.Error;
    public bool IsInfo => Kind == ActivityKind.Info;
}

/// <summary>
/// One outside service (EDDN, EDSM, Spansh, Inara...) as the status bar and Connections show it:
/// what it is doing, how much has gone out and come in, and what went wrong. A client for the service
/// reports here; the views only read it. Every method may be called from any thread. Counts are for this
/// session only.
/// </summary>
public sealed class ApiChannel : ObservableObject, IServiceReporter
{
    private static readonly TimeSpan PulseTime = TimeSpan.FromMilliseconds(450);
    /// <summary>Uploads accepted within this long of the last ones share a line in the log.</summary>
    private static readonly TimeSpan MergeWindow = TimeSpan.FromMinutes(2);
    private const int MaxLog = 50;

    private ApiState _state = ApiState.Off;
    private ApiState _beforePause = ApiState.Off;
    private long _sent, _refused, _received, _bytesIn, _errors;
    private int _queued;
    private bool _sendPulse, _receivePulse;
    private string? _lastProblem;
    private DateTimeOffset? _lastProblemAt, _lastAccepted, _lastReceived;
    private ServiceState _setup = new(ServiceReadiness.Off, "Turned off in Connections");
    private readonly DispatcherTimer _sendTimer, _receiveTimer;

    public ApiChannel(string name, string description, bool canPause = false)
    {
        Name = name;
        Description = description;
        CanPause = canPause;
        _sendTimer = new DispatcherTimer { Interval = PulseTime };
        _sendTimer.Tick += (_, _) => { _sendTimer.Stop(); SendPulse = false; };
        _receiveTimer = new DispatcherTimer { Interval = PulseTime };
        _receiveTimer.Tick += (_, _) => { _receiveTimer.Stop(); ReceivePulse = false; };
        TogglePauseCommand = new RelayCommand(TogglePause);
        ClearCommand = new RelayCommand(Clear);
    }

    public string Name { get; }
    public string Description { get; }

    /// <summary>The user can pause and resume it from the status bar (EDDN: it streams a lot of data).</summary>
    public bool CanPause { get; }

    public RelayCommand TogglePauseCommand { get; }

    /// <summary>Zeroes the counts and empties the log.</summary>
    public RelayCommand ClearCommand { get; }

    /// <summary>Raised when the user pauses or resumes; the client stops or starts its traffic.</summary>
    public event Action<bool>? PauseChanged;

    public ApiState State
    {
        get => _state;
        private set
        {
            if (!Set(ref _state, value)) return;
            OnPropertyChanged(nameof(IsPaused));
            OnPropertyChanged(nameof(IsOff));
            OnPropertyChanged(nameof(IsActive));
            OnPropertyChanged(nameof(IsError));
            OnPropertyChanged(nameof(CanTogglePause));
            OnPropertyChanged(nameof(StateText));
            RaiseCounts();
        }
    }

    public bool IsPaused => State == ApiState.Paused;
    public bool IsOff => State == ApiState.Off;
    public bool IsActive => State is ApiState.Idle or ApiState.Busy;
    public bool IsError => State == ApiState.Error;

    /// <summary>Uploads (events, messages) the service accepted.</summary>
    public long Sent { get => _sent; private set { if (Set(ref _sent, value)) RaiseCounts(); } }
    /// <summary>Uploads the service turned down for good.</summary>
    public long Refused { get => _refused; private set { if (Set(ref _refused, value)) RaiseCounts(); } }
    /// <summary>Messages (feed messages, lookup answers) that came in.</summary>
    public long Received { get => _received; private set { if (Set(ref _received, value)) RaiseCounts(); } }
    public long BytesIn { get => _bytesIn; private set { if (Set(ref _bytesIn, value)) RaiseCounts(); } }
    /// <summary>Failed attempts that are tried again (network, busy server...).</summary>
    public long Errors { get => _errors; private set { if (Set(ref _errors, value)) RaiseCounts(); } }
    /// <summary>Uploads waiting to go out.</summary>
    public int QueuedCount { get => _queued; private set { if (Set(ref _queued, value)) RaiseCounts(); } }

    /// <summary>True for a moment after something went out / came in (the bar's activity lights).</summary>
    public bool SendPulse { get => _sendPulse; private set => Set(ref _sendPulse, value); }
    public bool ReceivePulse { get => _receivePulse; private set => Set(ref _receivePulse, value); }

    /// <summary>Newest first, at most 50 lines.</summary>
    public ObservableCollection<ActivityEntry> Log { get; } = [];

    /// <summary>What the user has set up in Connections (on, off, missing a key).</summary>
    public ServiceState Setup
    {
        get => _setup;
        private set
        {
            if (!Set(ref _setup, value)) return;
            OnPropertyChanged(nameof(StateText));
            OnPropertyChanged(nameof(IsTurnedOff));
            OnPropertyChanged(nameof(CanTogglePause));
            RaiseCounts();
        }
    }

    /// <summary>The status bar's pause button works: the service is switched on, or traffic is running.</summary>
    public bool CanTogglePause => CanPause && (!IsTurnedOff || !IsOff);

    /// <summary>Switched off in Connections (the bar draws it dimmer than "not connected").</summary>
    public bool IsTurnedOff => Setup.Readiness == ServiceReadiness.Off;

    public string StateText => State switch
    {
        ApiState.Off => Setup.Readiness switch
        {
            ServiceReadiness.Off => "Turned off",
            ServiceReadiness.NeedsSetup => "Needs setup",
            _ => "Not connected",
        },
        ApiState.Busy => "Working",
        ApiState.Paused => "Live feed paused",
        ApiState.Error => "Error",
        _ => "Ready",
    };

    // ---- What the views show -------------------------------------------------------------------

    public string SentShort => Format.Count(Sent);
    public string ReceivedShort => Format.Count(Received);
    public string RefusedShort => Format.Count(Refused);
    public bool HasSent => Sent > 0;
    public bool HasReceived => Received > 0;
    public bool HasRefused => Refused > 0;
    public bool HasErrors => Errors > 0;
    public bool HasQueued => QueuedCount > 0;
    /// <summary>Anything to show in the counts (the bar hides an idle service's zeros).</summary>
    public bool HasCounts => HasSent || HasReceived || HasRefused;
    public bool HasActivity => HasCounts || HasErrors || HasQueued || Log.Count > 0 || HasExchange;

    public string SentText => Sent.ToString("#,0", CultureInfo.InvariantCulture);
    public string RefusedText => Refused.ToString("#,0", CultureInfo.InvariantCulture);
    public string ErrorsText => Errors.ToString("#,0", CultureInfo.InvariantCulture);
    public string QueuedText => QueuedCount.ToString("#,0", CultureInfo.InvariantCulture);
    public string ReceivedText => Received.ToString("#,0", CultureInfo.InvariantCulture) +
                                  (BytesIn > 0 ? $" · {Format.Bytes(BytesIn)}" : "");

    public string LastAcceptedText => _lastAccepted is { } t ? $"Last accepted {Clock(t)}" : "Nothing accepted yet";
    public string LastReceivedText => _lastReceived is { } t ? $"Last received {Clock(t)}" : "";

    /// <summary>The latest refusal or error, as the service put it.</summary>
    public string? LastProblem => _lastProblem is null ? null : $"{Clock(_lastProblemAt!.Value)}  {_lastProblem}";
    public bool HasProblem => _lastProblem is not null;
    /// <summary>Something was accepted after the latest problem: it is history now (shown dimmed).</summary>
    public bool ProblemRecovered => _lastProblemAt is { } p && _lastAccepted is { } a && a > p;

    public string ToolTip
    {
        get
        {
            var tip = $"{Name}: {Description}\n{StateText}" + (Setup.Text != StateText ? $" · {Setup.Text}" : "");
            if (IsOff && !HasActivity) return tip + PauseHint;
            tip += $"\nAccepted {SentText}";
            if (HasRefused) tip += $" · Refused {RefusedText}";
            if (HasQueued) tip += $" · Queued {QueuedText}";
            if (HasReceived) tip += $"\nReceived {ReceivedText}";
            if (HasErrors) tip += $"\nErrors {ErrorsText}";
            if (LastProblem is { } p) tip += (ProblemRecovered ? "\nEarlier, since recovered: " : "\nLast problem: ") + p;
            return tip + PauseHint;
        }
    }

    private string PauseHint => CanPause && CanTogglePause ? $"\nClick to {(IsPaused ? "resume" : "pause")} the live feed (sharing goes on)." : "";

    // ---- For the service client ---------------------------------------------------------------

    /// <summary>The settings for the service changed (see <see cref="ServiceHub"/>).</summary>
    public void Configured(ServiceState state) => Ui(() => Setup = state);

    /// <summary>Paused or resumed from Connections (the status bar's button raises <see cref="PauseChanged"/> instead).</summary>
    public void SetPaused(bool paused) => Ui(() =>
    {
        if (!CanPause || paused == IsPaused) return;
        if (paused) _beforePause = State;
        State = paused ? ApiState.Paused : _beforePause;
        Add(ActivityKind.Info, paused ? "Live feed paused" : "Live feed resumed");
    });

    /// <summary>The client is set up and ready (or connected).</summary>
    public void Connected() => Ui(() =>
    {
        if (State is ApiState.Paused or ApiState.Idle or ApiState.Busy) return;
        var wasOff = State == ApiState.Off;
        State = ApiState.Idle;
        if (wasOff) Add(ActivityKind.Info, "Ready");
    });

    /// <summary>The client is gone (turned off, or not built yet).</summary>
    public void Disconnected() => Ui(() =>
    {
        if (State is ApiState.Paused or ApiState.Off) return;
        State = ApiState.Off;
        Add(ActivityKind.Info, "Stopped");
    });

    /// <summary>A request went out (blinks the out light; counted once the service accepts it).</summary>
    public void RequestSent() => Ui(() =>
    {
        if (State != ApiState.Paused) State = ApiState.Busy;
        Pulse(send: true);
    });

    public void Uploaded(int items) => Ui(() =>
    {
        Sent += items;
        _lastAccepted = DateTimeOffset.Now;
        if (State is ApiState.Busy or ApiState.Error or ApiState.Off) State = ApiState.Idle;
        Add(ActivityKind.Accepted, "", items);
        RaiseCounts();
    });

    public void Rejected(int items, string reason) => Ui(() =>
    {
        Refused += items;
        Problem(reason);
        if (State != ApiState.Paused) State = ApiState.Error;
        Add(ActivityKind.Refused, items == 1 ? reason : $"{items:#,0} refused: {reason}");
    });

    public void Queued(int count) => Ui(() => QueuedCount = count);

    /// <summary>A response or stream message came in.</summary>
    public void DataReceived(long bytes = 0, int messages = 1) => Ui(() =>
    {
        Received += messages;
        BytesIn += bytes;
        if (messages > 0) _lastReceived = DateTimeOffset.Now;
        if (State is ApiState.Busy or ApiState.Off) State = ApiState.Idle;
        Pulse(send: false);
    });

    public void Note(string text) => Ui(() => Add(ActivityKind.Info, text));

    public void Failed(string message) => Ui(() =>
    {
        Errors++;
        Problem(message);
        if (State != ApiState.Paused) State = ApiState.Error;
        Add(ActivityKind.Error, message);
    });

    // ---- Internals --------------------------------------------------------------------------------

    private void TogglePause()
    {
        if (!CanPause) return;
        var pause = State != ApiState.Paused;
        if (pause) _beforePause = State;
        State = pause ? ApiState.Paused : _beforePause;
        Add(ActivityKind.Info, pause ? "Live feed paused" : "Live feed resumed");
        PauseChanged?.Invoke(pause);
    }

    private void Clear()
    {
        Sent = Refused = Received = BytesIn = Errors = 0;
        _lastProblem = null;
        _lastProblemAt = _lastAccepted = _lastReceived = null;
        Log.Clear();
        RaiseCounts();
    }

    private void Problem(string text)
    {
        _lastProblem = text;
        _lastProblemAt = DateTimeOffset.Now;
    }

    private void Add(ActivityKind kind, string text, int count = 1)
    {
        var now = DateTimeOffset.Now;
        if (kind == ActivityKind.Accepted && Log.Count > 0 && Log[0] is { IsAccepted: true } top && now - top.Time < MergeWindow)
        {
            top.Count += count;
            top.Time = now;
            return;
        }
        Log.Insert(0, new ActivityEntry(now, kind, text, count));
        while (Log.Count > MaxLog) Log.RemoveAt(Log.Count - 1);
        OnPropertyChanged(nameof(HasActivity));
    }

    private void Pulse(bool send)
    {
        var timer = send ? _sendTimer : _receiveTimer;
        if (send) SendPulse = true; else ReceivePulse = true;
        timer.Stop();
        timer.Start();
    }

    private static string Clock(DateTimeOffset t) => t.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    private void RaiseCounts()
    {
        foreach (var name in (string[])[nameof(SentShort), nameof(ReceivedShort), nameof(RefusedShort), nameof(HasSent),
                     nameof(HasReceived), nameof(HasRefused), nameof(HasErrors), nameof(HasQueued), nameof(HasCounts),
                     nameof(HasActivity), nameof(SentText), nameof(RefusedText), nameof(ErrorsText), nameof(QueuedText),
                     nameof(ReceivedText), nameof(LastAcceptedText), nameof(LastReceivedText), nameof(LastProblem),
                     nameof(HasProblem), nameof(ProblemRecovered), nameof(ToolTip)])
            OnPropertyChanged(name);
    }

    // ---- The last request and answer ----------------------------------------------------------

    /// <summary>Answers longer than this are cut (a route can be megabytes).</summary>
    public const int MaxExchange = 20_000;

    private string _lastRequest = "", _lastAnswer = "", _lastExchangeTitle = "";

    /// <summary>The last request, word for word (method, address and body).</summary>
    public string LastRequest { get => _lastRequest; private set => Set(ref _lastRequest, value); }

    /// <summary>The service's answer to it, word for word (cut at <see cref="MaxExchange"/> characters).</summary>
    public string LastAnswer { get => _lastAnswer; private set => Set(ref _lastAnswer, value); }

    /// <summary>"12:04:31 · HTTP 400 · 87 characters".</summary>
    public string LastExchangeTitle { get => _lastExchangeTitle; private set => Set(ref _lastExchangeTitle, value); }

    public bool HasExchange => LastRequest.Length > 0;

    /// <summary>Both, for copying into a message.</summary>
    public string ExchangeText => $"{LastRequest}\n\n--- answer ({LastExchangeTitle}) ---\n{LastAnswer}";

    public void Exchange(string request, int status, string answer)
    {
        var shown = Cut(answer);
        request = Cut(request);
        var title = $"{DateTimeOffset.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} · HTTP {status} · {answer.Length:#,0} characters";
        Ui(() =>
        {
            LastRequest = request;
            LastAnswer = shown;
            LastExchangeTitle = title;
            OnPropertyChanged(nameof(HasExchange));
            OnPropertyChanged(nameof(ExchangeText));
            OnPropertyChanged(nameof(HasActivity));
        });
    }

    private static string Cut(string text) =>
        text.Length > MaxExchange ? text[..MaxExchange] + $"\n… ({text.Length - MaxExchange:#,0} more characters)" : text;

    private static void Ui(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }
}

/// <summary>
/// The outside services the status bar shows. Each channel shows what is set up in Connections
/// ("Turned off", "Needs setup", "Not connected") until its client calls <see cref="ApiChannel.Connected"/>.
/// </summary>
public sealed class ApiActivity
{
    public ApiChannel Eddn { get; } = new("EDDN", "Live market, outfitting and exploration data from other players", canPause: true);
    public ApiChannel Edsm { get; } = new("EDSM", "Star map, logs and flight history");
    public ApiChannel Spansh { get; } = new("Spansh", "Routes and system data");
    public ApiChannel Inara { get; } = new("Inara", "Commander profile and logbook");

    /// <summary>The request/response services (EDDN has its own place in the bar).</summary>
    public IReadOnlyList<ApiChannel> Services => [Edsm, Spansh, Inara];

    public IReadOnlyList<ApiChannel> All => [Eddn, Edsm, Spansh, Inara];

    /// <summary>The channels as reporters for <see cref="ServiceHub"/> (EDAstro has no place in the bar).</summary>
    public IReadOnlyDictionary<ServiceId, IServiceReporter> Reporters => new Dictionary<ServiceId, IServiceReporter>
    {
        [ServiceId.Eddn] = Eddn,
        [ServiceId.Edsm] = Edsm,
        [ServiceId.Spansh] = Spansh,
        [ServiceId.Inara] = Inara,
    };

    /// <summary>
    /// Fake traffic so the bar can be seen working before any client exists. Started when the
    /// environment variable EDVEKTOR_DEMO_API is set.
    /// </summary>
    public void StartDemo()
    {
        var rng = new Random(7);
        foreach (var c in All) c.Connected();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            if (!Eddn.IsPaused && rng.NextDouble() < 0.8) Eddn.DataReceived(rng.Next(800, 6000), rng.Next(1, 6));
            if (!Eddn.IsPaused && rng.NextDouble() < 0.05) { Eddn.RequestSent(); Eddn.Uploaded(1); }
            if (!Eddn.IsPaused && rng.NextDouble() < 0.003) Eddn.Rejected(1, "journal/1 message refused (400): FAIL: JSON Schema validation: 'StarPos' is a required property");
            foreach (var c in Services)
            {
                if (rng.NextDouble() < 0.06) c.RequestSent();
                else if (c.State == ApiState.Busy && rng.NextDouble() < 0.4) c.Uploaded(rng.Next(1, 12));
            }
        };
        timer.Start();
    }
}
