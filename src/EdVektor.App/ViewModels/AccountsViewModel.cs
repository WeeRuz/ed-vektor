using EdVektor.App.Services;
using EdVektor.Services;

namespace EdVektor.App.ViewModels;

/// <summary>One service's line on the Accounts page: on, off or missing something, in words.</summary>
public sealed class ServiceStatusViewModel(ServiceId id) : ObservableObject
{
    private ServiceState _state = new(ServiceReadiness.Off, "");

    public ServiceId Id { get; } = id;
    public string Text => _state.Text;
    public bool IsReady => _state.Readiness == ServiceReadiness.Ready;
    public bool NeedsSetup => _state.Readiness == ServiceReadiness.NeedsSetup;
    public bool IsOff => _state.Readiness == ServiceReadiness.Off;

    public void Refresh(ServiceConfig config)
    {
        var state = config.State(Id);
        if (!Set(ref _state, state, nameof(Text))) return;
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(NeedsSetup));
        OnPropertyChanged(nameof(IsOff));
    }
}

/// <summary>A saved API key: a field to paste a new one, Save, Remove and Check.</summary>
public sealed class ApiKeyViewModel : ObservableObject
{
    private readonly Connections _connections;
    private readonly ServiceId _service;
    private readonly Func<AccountSettings, string> _get;
    private readonly Action<AccountSettings, string> _set;
    private string _input = "";
    private string? _checkText;
    private bool _checkOk;
    private bool _checking;

    public ApiKeyViewModel(Connections connections, ServiceId service,
        Func<AccountSettings, string> get, Action<AccountSettings, string> set)
    {
        _connections = connections;
        _service = service;
        _get = get;
        _set = set;
        SaveCommand = new RelayCommand(Save);
        RemoveCommand = new RelayCommand(Remove);
        CheckCommand = new RelayCommand(Check);
    }

    public RelayCommand SaveCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand CheckCommand { get; }

    /// <summary>The key being pasted; cleared once saved.</summary>
    public string Input
    {
        get => _input;
        set
        {
            if (Set(ref _input, value ?? "")) OnPropertyChanged(nameof(CanSave));
        }
    }

    public bool CanSave => Input.Trim().Length > 0;

    private string Stored => _get(_connections.Accounts);

    public bool IsSaved => SecretBox.HasValue(Stored);

    public string Watermark => IsSaved ? "Paste a new key to replace the saved one" : "Paste your API key";

    /// <summary>"Saved (…a1b2), encrypted on this PC for your Windows account".</summary>
    public string Detail
    {
        get
        {
            if (!IsSaved) return "No key saved.";
            var key = SecretBox.Open(Stored);
            if (key.Length == 0) return "A key is saved but cannot be read on this PC or user account. Paste it again.";
            return $"Saved ({SecretBox.Hint(key)}), {SecretBox.KeptText}.";
        }
    }

    public bool IsUnreadable => IsSaved && SecretBox.Open(Stored).Length == 0;

    public string? CheckText { get => _checkText; private set => Set(ref _checkText, value); }
    public bool CheckOk { get => _checkOk; private set => Set(ref _checkOk, value); }
    public bool IsChecking { get => _checking; private set => Set(ref _checking, value); }

    private void Save()
    {
        if (!CanSave) return;
        var sealedKey = SecretBox.Seal(Input);
        Input = "";
        CheckText = null;
        _connections.Update(a => _set(a, sealedKey));
    }

    private void Remove()
    {
        CheckText = null;
        _connections.Update(a => _set(a, ""));
    }

    private async void Check()
    {
        if (IsChecking) return;
        IsChecking = true;
        CheckText = "Checking…";
        try
        {
            var result = await _connections.Hub.CheckAsync(_service);
            CheckOk = result.Ok;
            CheckText = result.Message;
        }
        catch (Exception ex)
        {
            CheckOk = false;
            CheckText = "The check failed: " + ex.Message;
        }
        finally
        {
            IsChecking = false;
        }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(IsSaved));
        OnPropertyChanged(nameof(IsUnreadable));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(Watermark));
    }
}

/// <summary>
/// Accounts &amp; sync: which outside services the app may use, with the keys they need. Every change is
/// saved at once and passed on to the service clients (see <see cref="Connections"/>).
/// </summary>
public sealed class AccountsViewModel : ObservableObject
{
    private readonly Connections _c;
    private bool _showEddnOptions;
    private bool _showInaraOptions;
    private bool _showCapiOptions;

    public AccountsViewModel(Connections connections)
    {
        _c = connections;
        EdsmKey = new ApiKeyViewModel(connections, ServiceId.Edsm, a => a.Edsm.ApiKey, (a, v) => a.Edsm.ApiKey = v);
        InaraKey = new ApiKeyViewModel(connections, ServiceId.Inara, a => a.Inara.ApiKey, (a, v) => a.Inara.ApiKey = v);
        Statuses = Enum.GetValues<ServiceId>().ToDictionary(id => id, id => new ServiceStatusViewModel(id));
        ToggleEddnOptionsCommand = new RelayCommand(() => ShowEddnOptions = !ShowEddnOptions);
        ToggleInaraOptionsCommand = new RelayCommand(() => ShowInaraOptions = !ShowInaraOptions);
        ToggleCapiOptionsCommand = new RelayCommand(() => ShowCapiOptions = !ShowCapiOptions);
        connections.Changed += Refresh;
        Refresh();
    }

    private AccountSettings A => _c.Accounts;

    public string KeptText => SecretBox.Encrypts
        ? "API keys are encrypted for your Windows account before they are saved, so the settings file is useless on another PC."
        : "API keys are saved in a settings file only your user account can read. This system has no Windows encryption, so they are not encrypted.";
    public string SoftwareText => $"The services see this app as \"{_c.Software.Name}\" {_c.Software.Version}.";

    private IReadOnlyDictionary<ServiceId, ServiceStatusViewModel> Statuses { get; }
    public ServiceStatusViewModel EddnStatus => Statuses[ServiceId.Eddn];
    public ServiceStatusViewModel EdsmStatus => Statuses[ServiceId.Edsm];
    public ServiceStatusViewModel InaraStatus => Statuses[ServiceId.Inara];
    public ServiceStatusViewModel EdAstroStatus => Statuses[ServiceId.EdAstro];
    public ServiceStatusViewModel SpanshStatus => Statuses[ServiceId.Spansh];
    public ServiceStatusViewModel CapiStatus => Statuses[ServiceId.Capi];

    // ---- EDDN ----
    public bool EddnReceive { get => A.Eddn.Receive; set => Change(a => a.Eddn.Receive = value); }
    public bool EddnShare { get => A.Eddn.Share; set => Change(a => a.Eddn.Share = value); }
    public bool EddnPaused { get => A.Eddn.Paused; set => Change(a => a.Eddn.Paused = value); }
    public bool EddnTestMode { get => A.Eddn.TestMode; set => Change(a => a.Eddn.TestMode = value); }
    public bool EddnOn => A.Eddn.Receive || A.Eddn.Share;
    /// <summary>A test build always uses the test schemas, whatever the switch says.</summary>
    public bool EddnTestForced => _c.Software.IsPrerelease;

    public bool ShowEddnOptions { get => _showEddnOptions; set => Set(ref _showEddnOptions, value); }
    public RelayCommand ToggleEddnOptionsCommand { get; }

    // ---- EDSM ----
    public bool EdsmSync
    {
        get => A.Edsm.Sync;
        set => Change(a =>
        {
            a.Edsm.Sync = value;
            // Most commanders use the same name on EDSM as in the game.
            if (value && a.Edsm.CommanderName.Trim().Length == 0 && _c.JournalCommander is { Length: > 0 } cmdr)
                a.Edsm.CommanderName = cmdr;
        });
    }

    public string EdsmCommander { get => A.Edsm.CommanderName; set => Change(a => a.Edsm.CommanderName = (value ?? "").Trim()); }
    public string EdsmCommanderWatermark => _c.JournalCommander is { Length: > 0 } c ? c : "Your commander name on EDSM";
    public ApiKeyViewModel EdsmKey { get; }
    public bool EdsmLookups { get => A.Edsm.Lookups; set => Change(a => a.Edsm.Lookups = value); }
    public string EdsmKeyPage => ServiceEndpoints.Edsm.ApiKeyPage;

    // ---- Inara ----
    public bool InaraSync { get => A.Inara.Sync; set => Change(a => a.Inara.Sync = value); }
    public ApiKeyViewModel InaraKey { get; }
    public bool InaraDeveloperMode { get => A.Inara.DeveloperMode; set => Change(a => a.Inara.DeveloperMode = value); }
    public string InaraKeyPage => ServiceEndpoints.Inara.ApiKeyPage;
    public bool ShowInaraOptions { get => _showInaraOptions; set => Set(ref _showInaraOptions, value); }
    public RelayCommand ToggleInaraOptionsCommand { get; }

    // ---- Spansh and EDAstro ----
    public bool SpanshLookups { get => A.Spansh.Lookups; set => Change(a => a.Spansh.Lookups = value); }
    public bool EdAstroSend { get => A.EdAstro.Send; set => Change(a => a.EdAstro.Send = value); }

    // ---- Frontier Companion API ----
    public bool CapiEnabled { get => A.Capi.Enabled; set => Change(a => a.Capi.Enabled = value); }
    public string CapiClientId { get => A.Capi.ClientId; set => Change(a => a.Capi.ClientId = (value ?? "").Trim()); }
    public string CapiSignedInText => A.Capi.SignedInAs is { Length: > 0 } who
        ? $"Signed in as CMDR {who}."
        : "Not signed in. Signing in with Frontier comes with the Companion API client.";
    public string CapiPortal => ServiceEndpoints.Capi.DeveloperPortal;
    public bool ShowCapiOptions { get => _showCapiOptions; set => Set(ref _showCapiOptions, value); }
    public RelayCommand ToggleCapiOptionsCommand { get; }

    private void Change(Action<AccountSettings> change) => _c.Update(change);

    private void Refresh()
    {
        foreach (var s in Statuses.Values) s.Refresh(_c.Config);
        EdsmKey.Refresh();
        InaraKey.Refresh();
        foreach (var name in (string[])
                 [nameof(EddnReceive), nameof(EddnShare), nameof(EddnPaused), nameof(EddnTestMode), nameof(EddnOn),
                  nameof(EdsmSync), nameof(EdsmCommander), nameof(EdsmLookups), nameof(InaraSync), nameof(InaraDeveloperMode),
                  nameof(SpanshLookups), nameof(EdAstroSend), nameof(CapiEnabled), nameof(CapiClientId), nameof(CapiSignedInText)])
            OnPropertyChanged(name);
    }
}
