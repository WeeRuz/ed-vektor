using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Settings. Tabs: General (the journal folder, the menu, the status bar, how systems are drawn, updates, bug reports)
/// and Themes (the app's look). The voice is in System › Alerts.
/// </summary>
public sealed class SettingsViewModel : ObservableObject, IPageTabs
{
    public const string GeneralTab = "general";
    public const string ThemesTab = "themes";
    private PageTabViewModel _tab;

    private readonly SettingsStore _store;
    private readonly JournalService _journal;
    private string _folderInput;

    private readonly MainViewModel _shell;

    public SettingsViewModel(SettingsStore store, JournalService journal, MainViewModel shell)
    {
        _shell = shell;
        Tabs =
        [
            new(GeneralTab, "General", "The journal folder, the menu, the status bar, how systems are drawn, updates and bug reports.", Select),
            new(ThemesTab, "Themes", "The app's colours. A new theme is used from the next start.", Select),
        ];
        var saved = store.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Settings));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
        Themes = new ThemesViewModel(store, () =>
            (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown());
        UseTabsCommand = new RelayCommand(() => shell.MenuLayout = MenuLayout.Tabs);
        UseRailCommand = new RelayCommand(() => shell.MenuLayout = MenuLayout.Rail);
        UseDockCommand = new RelayCommand(() => shell.MenuLayout = MenuLayout.Dock);
        EditMenuCommand = new RelayCommand(() => shell.Navigate(SectionId.MenuEditor));
        UsePageBarCommand = new RelayCommand(() => shell.PageTabStyle = PageTabStyle.Bar);
        UsePageHeadingCommand = new RelayCommand(() => shell.PageTabStyle = PageTabStyle.Heading);
        UsePageSwitchCommand = new RelayCommand(() => shell.PageTabStyle = PageTabStyle.Switch);
        UsePageSideCommand = new RelayCommand(() => shell.PageTabStyle = PageTabStyle.Side);
        UseSystemStripCommand = new RelayCommand(() => shell.SystemView.Style = SystemViewStyle.Strip);
        UseSystemRowsCommand = new RelayCommand(() => shell.SystemView.Style = SystemViewStyle.Rows);
        UseSystemOrreryCommand = new RelayCommand(() => shell.SystemView.Style = SystemViewStyle.Orrery);
        shell.SystemView.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemViewOption.HighValue))
            {
                OnPropertyChanged(nameof(HighValueText));
                OnPropertyChanged(nameof(HighValueSlider));
            }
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

    // ---- Tabs ----

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public bool IsGeneralTab => _tab.Key == GeneralTab;
    public bool IsThemesTab => _tab.Key == ThemesTab;

    /// <summary>Settings › Themes.</summary>
    public ThemesViewModel Themes { get; }

    /// <summary>Opens the General tab (updates and bug reports live there).</summary>
    public void ShowGeneral() => Select(Tabs[0]);

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsGeneralTab));
        OnPropertyChanged(nameof(IsThemesTab));
        _store.Current.SectionPages[nameof(SectionId.Settings)] = tab.Key;
        _store.Save();
    }

    // ---- Report a bug ----

    /// <summary>A prefilled GitHub issue, sent by you from the browser.</summary>
    public BugReportViewModel BugReport => _bugReport ??= new BugReportViewModel(_store, _shell);
    private BugReportViewModel? _bugReport;

    // ---- Updates ----

    /// <summary>New versions on GitHub: the check, the release notes, and installing when you choose to.</summary>
    public UpdateService Updates => _shell.Updates;

    // ---- System view ----
    public RelayCommand UseSystemStripCommand { get; }
    public RelayCommand UseSystemRowsCommand { get; }
    public bool IsSystemStrip => _shell.SystemView.IsStrip;
    public RelayCommand UseSystemOrreryCommand { get; }
    public bool IsSystemRows => _shell.SystemView.IsRows;
    public bool IsSystemOrrery => _shell.SystemView.IsOrrery;

    // ---- High value ----

    private const double SliderMin = 100_000, SliderMax = 100_000_000;

    /// <summary>The threshold as typed: digits, with or without separators; "2.5M" and "800k" work too.</summary>
    public string HighValueText
    {
        get => _shell.SystemView.HighValue.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture);
        set
        {
            if (ParseCredits(value) is { } v) _shell.SystemView.HighValue = v;
            OnPropertyChanged();
        }
    }

    /// <summary>The slider, 0 to 1 on a log scale from 100k to 100M, rounded to two significant digits.</summary>
    public double HighValueSlider
    {
        get => Math.Clamp(Math.Log(_shell.SystemView.HighValue / SliderMin) / Math.Log(SliderMax / SliderMin), 0, 1);
        set
        {
            var raw = SliderMin * Math.Pow(SliderMax / SliderMin, Math.Clamp(value, 0, 1));
            var step = Math.Pow(10, Math.Floor(Math.Log10(raw)) - 1);
            _shell.SystemView.HighValue = (long)(Math.Round(raw / step) * step);
        }
    }

    /// <summary>The notable body rules (Settings › Notable bodies).</summary>
    public NotableOption Notable => _shell.Notable;
    public NotableSignalsOption NotableSignals => _shell.NotableSignals;

    public RelayCommand ResetHighValueCommand => new(() => _shell.SystemView.HighValue = SystemViewOption.DefaultHighValue);

    internal static long? ParseCredits(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().ToUpperInvariant().Replace("CR", "").Replace(" ", "").Replace("\u00A0", "").Replace("_", "").Trim();
        double mult = 1;
        if (t.EndsWith('K')) { mult = 1e3; t = t[..^1]; }
        else if (t.EndsWith('M')) { mult = 1e6; t = t[..^1]; }
        else if (t.EndsWith('B')) { mult = 1e9; t = t[..^1]; }
        // With a suffix a comma is a decimal point ("2,5M"); without one, commas and dots group thousands.
        t = mult > 1 ? t.Replace(',', '.') : t.Replace(",", "").Replace(".", "");
        if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return null;
        var credits = (long)Math.Round(v * mult);
        return credits > 0 ? credits : null;
    }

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

    /// <summary>Opens System › Menu editor.</summary>
    public RelayCommand EditMenuCommand { get; }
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
