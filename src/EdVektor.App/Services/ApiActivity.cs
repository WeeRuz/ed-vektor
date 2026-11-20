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

/// <summary>
/// One outside service (EDDN, EDSM, Spansh, Inara...) as the status bar shows it: what it is doing and
/// how much has gone out and come in. A client for the service reports here; the bar only reads it.
/// Every method may be called from any thread.
/// </summary>
public sealed class ApiChannel : ObservableObject, IServiceReporter
{
    private static readonly TimeSpan PulseTime = TimeSpan.FromMilliseconds(450);

    private ApiState _state = ApiState.Off;
    private ApiState _beforePause = ApiState.Off;
    private long _sent, _received, _bytesIn, _errors;
    private bool _sendPulse, _receivePulse;
    private string? _lastError;
    private ServiceState _setup = new(ServiceReadiness.Off, "Turned off in Accounts & sync");
    private DateTimeOffset? _lastActivity;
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
    }

    public string Name { get; }
    public string Description { get; }

    /// <summary>The user can pause and resume it from the status bar (EDDN: it streams a lot of data).</summary>
    public bool CanPause { get; }

    public RelayCommand TogglePauseCommand { get; }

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
            OnPropertyChanged(nameof(ToolTip));
        }
    }

    public bool IsPaused => State == ApiState.Paused;
    public bool IsOff => State == ApiState.Off;
    public bool IsActive => State is ApiState.Idle or ApiState.Busy;
    public bool IsError => State == ApiState.Error;

    /// <summary>Requests (or messages) sent.</summary>
    public long Sent { get => _sent; private set { if (Set(ref _sent, value)) RaiseCounts(); } }
    /// <summary>Responses (or stream messages) received.</summary>
    public long Received { get => _received; private set { if (Set(ref _received, value)) RaiseCounts(); } }
    public long BytesIn { get => _bytesIn; private set { if (Set(ref _bytesIn, value)) RaiseCounts(); } }
    public long Errors { get => _errors; private set { if (Set(ref _errors, value)) RaiseCounts(); } }

    /// <summary>True for a moment after something went out / came in (the bar's activity lights).</summary>
    public bool SendPulse { get => _sendPulse; private set => Set(ref _sendPulse, value); }
    public bool ReceivePulse { get => _receivePulse; private set => Set(ref _receivePulse, value); }

    /// <summary>What the user has set up in Accounts &amp; sync (on, off, missing a key).</summary>
    public ServiceState Setup
    {
        get => _setup;
        private set
        {
            if (!Set(ref _setup, value)) return;
            OnPropertyChanged(nameof(StateText));
            OnPropertyChanged(nameof(ToolTip));
            OnPropertyChanged(nameof(IsTurnedOff));
            OnPropertyChanged(nameof(CanTogglePause));
        }
    }

    /// <summary>The status bar's pause button works: the service is switched on, or traffic is running.</summary>
    public bool CanTogglePause => CanPause && (!IsTurnedOff || !IsOff);

    /// <summary>Switched off in Accounts &amp; sync (the bar draws it dimmer than "not connected").</summary>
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
        ApiState.Paused => "Paused",
        ApiState.Error => "Error",
        _ => "Ready",
    };

    /// <summary>Short count for the bar: "1.2k" messages in.</summary>
    public string ReceivedShort => Format.Count(Received);

    public string ToolTip =>
        $"{Name}: {Description}\n{StateText}" +
        (Setup.Text != StateText ? $" · {Setup.Text}" : "") +
        (IsOff ? "" : $"\nOut {Sent:#,0} · In {Received:#,0} · {Format.Bytes(BytesIn)}") +
        (Errors > 0 ? $"\nErrors {Errors:#,0}" + (_lastError is null ? "" : $": {_lastError}") : "") +
        (_lastActivity is { } t ? $"\nLast activity {t.ToLocalTime():HH:mm:ss}" : "") +
        (CanPause ? $"\nClick to {(IsPaused ? "resume" : "pause")}." : "");

    // ---- For the service client ---------------------------------------------------------------

    /// <summary>The settings for the service changed (see <see cref="ServiceHub"/>).</summary>
    public void Configured(ServiceState state) => Ui(() => Setup = state);

    /// <summary>Paused or resumed from Accounts &amp; sync (the status bar's button raises <see cref="PauseChanged"/> instead).</summary>
    public void SetPaused(bool paused) => Ui(() =>
    {
        if (!CanPause || paused == IsPaused) return;
        if (paused) _beforePause = State;
        State = paused ? ApiState.Paused : _beforePause;
    });

    /// <summary>The client is set up and ready (or connected).</summary>
    public void Connected() => Ui(() => { if (State != ApiState.Paused) State = ApiState.Idle; });

    /// <summary>The client is gone (turned off, or not built yet).</summary>
    public void Disconnected() => Ui(() => { if (State != ApiState.Paused) State = ApiState.Off; });

    /// <summary>A request went out.</summary>
    public void RequestSent() => Ui(() =>
    {
        Sent++;
        if (State != ApiState.Paused) State = ApiState.Busy;
        Pulse(send: true);
    });

    /// <summary>A response or stream message came in.</summary>
    public void DataReceived(long bytes = 0, int messages = 1) => Ui(() =>
    {
        Received += messages;
        BytesIn += bytes;
        if (State is ApiState.Busy or ApiState.Error or ApiState.Off) State = ApiState.Idle;
        Pulse(send: false);
    });

    public void Failed(string message) => Ui(() =>
    {
        Errors++;
        _lastError = message;
        if (State != ApiState.Paused) State = ApiState.Error;
    });

    // ---- Internals --------------------------------------------------------------------------------

    private void TogglePause()
    {
        if (!CanPause) return;
        var pause = State != ApiState.Paused;
        if (pause) _beforePause = State;
        State = pause ? ApiState.Paused : _beforePause;
        PauseChanged?.Invoke(pause);
    }

    private void Pulse(bool send)
    {
        _lastActivity = DateTimeOffset.Now;
        var timer = send ? _sendTimer : _receiveTimer;
        if (send) SendPulse = true; else ReceivePulse = true;
        timer.Stop();
        timer.Start();
    }

    private void RaiseCounts()
    {
        OnPropertyChanged(nameof(ReceivedShort));
        OnPropertyChanged(nameof(ToolTip));
    }

    private static void Ui(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }
}

/// <summary>
/// The outside services the status bar shows. No client is built yet; each channel shows what is set up in
/// Accounts &amp; sync ("Turned off", "Needs setup", "Not connected") until its client calls
/// <see cref="ApiChannel.Connected"/>.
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

    /// <summary>The channels as reporters for <see cref="ServiceHub"/> (EDAstro and the Companion API have no place in the bar).</summary>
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
            foreach (var c in Services)
            {
                if (rng.NextDouble() < 0.06) c.RequestSent();
                else if (c.State == ApiState.Busy && rng.NextDouble() < 0.4) c.DataReceived(rng.Next(200, 40000));
            }
        };
        timer.Start();
    }
}
