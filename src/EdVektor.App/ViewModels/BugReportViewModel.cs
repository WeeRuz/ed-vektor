using System.Diagnostics;
using System.Runtime.InteropServices;
using EdVektor.App.Services;
using EdVektor.Services.Feedback;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Settings › Report a bug. Opens a prefilled GitHub "new issue" page in the browser; the person sends it with their own
/// GitHub account. The app never posts anything itself, so no token is kept anywhere. The draft is saved as it is typed.
/// </summary>
public sealed class BugReportViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly MainViewModel _shell;
    private string _status = "";

    public BugReportViewModel(SettingsStore store, MainViewModel shell)
    {
        _store = store;
        _shell = shell;
        shell.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.BugReportFrom)) OnPropertyChanged(nameof(InfoText)); };
        OpenCommand = new RelayCommand(Open);
        ClearCommand = new RelayCommand(Clear);
    }

    private BugReportSettings Settings => _store.Current.BugReport;

    public string Title { get => Settings.Title; set { Settings.Title = value ?? ""; Changed(nameof(Title)); } }
    public string What { get => Settings.What; set { Settings.What = value ?? ""; Changed(nameof(What)); } }
    public string Steps { get => Settings.Steps; set { Settings.Steps = value ?? ""; Changed(nameof(Steps)); } }
    public bool IncludeInfo { get => Settings.IncludeInfo; set { Settings.IncludeInfo = value; Changed(nameof(IncludeInfo)); OnPropertyChanged(nameof(InfoText)); } }

    public int MaxTitle => BugReport.MaxTitle;
    public int MaxText => BugReport.MaxText;

    /// <summary>What goes along: version, system and the open page. Shown so nothing is sent unseen.</summary>
    public string InfoText => IncludeInfo ? CurrentInfo() : "Nothing about this computer is added.";

    public bool HasStatus => _status.Length > 0;
    public string Status { get => _status; private set { if (Set(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }

    public RelayCommand OpenCommand { get; }
    public RelayCommand ClearCommand { get; }

    /// <summary>The issue text, for the Copy button (if the browser cannot be opened).</summary>
    public string IssueText => $"{BugReport.Title(Input())}\n\n{BugReport.Body(Input())}";

    /// <summary>Refreshes the lines about the app (the open page changes).</summary>
    public void Refresh() => OnPropertyChanged(nameof(InfoText));

    private BugReport.Input Input() => new(Title, What, Steps, IncludeInfo ? CurrentInfo() : null);

    private string CurrentInfo()
    {
        var version = System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "unknown";
        // The commit hash after "+" is noise here.
        var plus = version.IndexOf('+');
        if (plus > 0) version = version[..plus];
        var fromSource = File.Exists(Path.Combine(AppContext.BaseDirectory, "EDVektor.dll"));
        return BugReport.Info(version, RuntimeInformation.OSDescription, RuntimeInformation.FrameworkDescription, _shell.BugReportFrom ?? _shell.PageName(), fromSource);
    }

    private void Open()
    {
        if (string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(What))
        {
            Status = "Write a short title or say what happened first.";
            return;
        }
        _store.Save();
        try
        {
            Process.Start(new ProcessStartInfo(BugReport.Url(Input())) { UseShellExecute = true });
            Status = "Opened on GitHub. Read it through and press Submit new issue there. Your draft stays here until you clear it.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Status = "Could not open the browser. Use Copy text and paste it at github.com/" + BugReport.Repository + "/issues/new.";
        }
    }

    private void Clear()
    {
        Settings.Title = Settings.What = Settings.Steps = "";
        _store.Save();
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(What));
        OnPropertyChanged(nameof(Steps));
        Status = "";
    }

    private void Changed(string name)
    {
        OnPropertyChanged(name);
        _store.Save();
    }
}
