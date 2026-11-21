using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>Settings: the journal folder, the menu layout and where the status bar is.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly JournalService _journal;
    private string _folderInput;

    private readonly MainViewModel _shell;

    public SettingsViewModel(SettingsStore store, JournalService journal, MainViewModel shell)
    {
        _shell = shell;
        UseTabsCommand = new RelayCommand(() => shell.MenuLayout = MenuLayout.Tabs);
        UseRailCommand = new RelayCommand(() => shell.MenuLayout = MenuLayout.Rail);
        UseDockCommand = new RelayCommand(() => shell.MenuLayout = MenuLayout.Dock);
        UsePageBarCommand = new RelayCommand(() => shell.PageTabStyle = PageTabStyle.Bar);
        UsePageHeadingCommand = new RelayCommand(() => shell.PageTabStyle = PageTabStyle.Heading);
        UsePageSwitchCommand = new RelayCommand(() => shell.PageTabStyle = PageTabStyle.Switch);
        UsePageSideCommand = new RelayCommand(() => shell.PageTabStyle = PageTabStyle.Side);
        UseSystemStripCommand = new RelayCommand(() => shell.SystemView.Style = SystemViewStyle.Strip);
        UseSystemRowsCommand = new RelayCommand(() => shell.SystemView.Style = SystemViewStyle.Rows);
        UseSystemOrreryCommand = new RelayCommand(() => shell.SystemView.Style = SystemViewStyle.Orrery);
        HighValueChoices = SystemViewOption.HighValueChoices
            .Select(v => new HighValueChoice(Format.CreditsShort(v), v, shell.SystemView)).ToList();
        shell.SystemView.PropertyChanged += (_, _) =>
        {
            foreach (var c in HighValueChoices) c.Refresh();
            OnPropertyChanged(nameof(IsSystemStrip));
            OnPropertyChanged(nameof(IsSystemRows));
            OnPropertyChanged(nameof(IsSystemOrrery));
        };
        UseStatusBottomCommand = new RelayCommand(() => shell.StatusBarPlacement = StatusBarPlacement.Bottom);
        UseStatusTopCommand = new RelayCommand(() => shell.StatusBarPlacement = StatusBarPlacement.Top);
        UseStatusSideCommand = new RelayCommand(() => shell.StatusBarPlacement = StatusBarPlacement.Side);
        UseStatusHiddenCommand = new RelayCommand(() => shell.StatusBarPlacement = StatusBarPlacement.Hidden);
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.StatusBarPlacement))
            {
                OnPropertyChanged(nameof(IsStatusBottom));
                OnPropertyChanged(nameof(IsStatusTop));
                OnPropertyChanged(nameof(IsStatusSide));
                OnPropertyChanged(nameof(IsStatusHidden));
            }
            if (e.PropertyName is nameof(MainViewModel.PageTabStyle))
            {
                OnPropertyChanged(nameof(IsPageBar));
                OnPropertyChanged(nameof(IsPageHeading));
                OnPropertyChanged(nameof(IsPageSwitch));
                OnPropertyChanged(nameof(IsPageSide));
            }
            if (e.PropertyName is nameof(MainViewModel.MenuLayout))
            {
                OnPropertyChanged(nameof(IsTabs));
                OnPropertyChanged(nameof(IsRail));
                OnPropertyChanged(nameof(IsDock));
            }
        };

        _store = store;
        _journal = journal;
        DefaultFolder = JournalLocator.DefaultFolder();
        _folderInput = ActiveFolder;
        ApplyCommand = new RelayCommand(Apply);
        UseDefaultCommand = new RelayCommand(UseDefault);
        journal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(JournalService.Folder)) OnPropertyChanged(nameof(IsChanged));
        };
    }

    // ---- System view ----
    public RelayCommand UseSystemStripCommand { get; }
    public RelayCommand UseSystemRowsCommand { get; }
    public bool IsSystemStrip => _shell.SystemView.IsStrip;
    public RelayCommand UseSystemOrreryCommand { get; }
    public bool IsSystemRows => _shell.SystemView.IsRows;
    public bool IsSystemOrrery => _shell.SystemView.IsOrrery;

    // ---- High value ----
    public IReadOnlyList<HighValueChoice> HighValueChoices { get; }

    // ---- Page tabs ----
    public RelayCommand UsePageBarCommand { get; }
    public RelayCommand UsePageHeadingCommand { get; }
    public RelayCommand UsePageSwitchCommand { get; }
    public RelayCommand UsePageSideCommand { get; }
    public bool IsPageBar => _shell.PageTabStyle == PageTabStyle.Bar;
    public bool IsPageHeading => _shell.PageTabStyle == PageTabStyle.Heading;
    public bool IsPageSwitch => _shell.PageTabStyle == PageTabStyle.Switch;
    public bool IsPageSide => _shell.PageTabStyle == PageTabStyle.Side;

    // ---- Menu layout ----
    public RelayCommand UseTabsCommand { get; }
    public RelayCommand UseRailCommand { get; }
    public RelayCommand UseDockCommand { get; }
    public bool IsTabs => _shell.IsTabsNav;
    public bool IsRail => _shell.IsRailNav;
    public bool IsDock => _shell.IsDockNav;

    // ---- Status bar ----
    public RelayCommand UseStatusBottomCommand { get; }
    public RelayCommand UseStatusTopCommand { get; }
    public RelayCommand UseStatusSideCommand { get; }
    public RelayCommand UseStatusHiddenCommand { get; }
    public bool IsStatusBottom => _shell.IsStatusBottom;
    public bool IsStatusTop => _shell.IsStatusTop;
    public bool IsStatusSide => _shell.IsStatusSide;
    public bool IsStatusHidden => _shell.IsStatusHidden;

    // ---- Journal folder ----
    public RelayCommand ApplyCommand { get; }
    public RelayCommand UseDefaultCommand { get; }

    /// <summary>Where the game writes its journal on this computer, as far as we can tell.</summary>
    public string DefaultFolder { get; }

    /// <summary>The folder the app reads: the user's choice, or the default.</summary>
    public string ActiveFolder => _store.Current.JournalFolder ?? DefaultFolder;

    public bool IsDefault => _store.Current.JournalFolder is null;

    /// <summary>The folder in the text box (not yet in use until applied).</summary>
    public string FolderInput
    {
        get => _folderInput;
        set
        {
            if (!Set(ref _folderInput, value ?? "")) return;
            OnPropertyChanged(nameof(IsChanged));
            OnPropertyChanged(nameof(FolderCheck));
            OnPropertyChanged(nameof(FolderOk));
        }
    }

    /// <summary>The text box differs from the folder in use.</summary>
    public bool IsChanged => !SamePath(FolderInput.Trim(), _journal.Folder);

    public bool FolderOk => JournalFiles.HasJournals(FolderInput.Trim());

    /// <summary>What is in the folder in the text box.</summary>
    public string FolderCheck
    {
        get
        {
            var folder = FolderInput.Trim();
            if (folder.Length == 0) return "Enter a folder.";
            if (!Directory.Exists(folder)) return "The folder does not exist.";
            var files = JournalFiles.List(folder);
            if (files.Count == 0) return "No journal files (Journal.*.log) in this folder.";
            var newest = File.GetLastWriteTime(files[^1]);
            return $"{files.Count:#,0} journal files, the newest written {newest:d MMM yyyy HH:mm}.";
        }
    }

    /// <summary>Picks a folder from the folder dialog and applies it.</summary>
    public void Choose(string folder)
    {
        FolderInput = folder;
        Apply();
    }

    private void Apply()
    {
        var folder = FolderInput.Trim();
        if (folder.Length == 0) { UseDefault(); return; }
        _store.Current.JournalFolder = SamePath(folder, DefaultFolder) ? null : folder;
        Save(folder);
    }

    private void UseDefault()
    {
        _store.Current.JournalFolder = null;
        _folderInput = DefaultFolder;
        OnPropertyChanged(nameof(FolderInput));
        OnPropertyChanged(nameof(FolderCheck));
        OnPropertyChanged(nameof(FolderOk));
        Save(DefaultFolder);
    }

    private void Save(string folder)
    {
        _store.Save();
        if (!SamePath(folder, _journal.Folder)) _journal.Start(folder);
        OnPropertyChanged(nameof(ActiveFolder));
        OnPropertyChanged(nameof(IsDefault));
        OnPropertyChanged(nameof(IsChanged));
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}

/// <summary>One of the high value thresholds in Settings.</summary>
public sealed class HighValueChoice(string label, long value, SystemViewOption option) : ObservableObject
{
    public string Label { get; } = label;
    public bool IsActive => option.HighValue == value;
    public RelayCommand SelectCommand { get; } = new(() => option.HighValue = value);
    public void Refresh() => OnPropertyChanged(nameof(IsActive));
}
