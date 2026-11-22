using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>Commander › Discoveries and its tabs: Unsold data, Firsts, Sales, Lost and Codex.</summary>
public sealed class DiscoveriesViewModel : ObservableObject, IPageTabs
{
    public const string UnsoldTab = "unsold";
    public const string FirstsTab = "firsts";
    public const string SalesTab = "sales";
    public const string LostTab = "lost";
    public const string CodexTab = "codex";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public DiscoveriesViewModel(ExplorationHistoryService history, ExobiologyService exobiology, DiscoveryLogService log,
        SettingsStore? settings = null)
    {
        _settings = settings;
        Unsold = new UnsoldViewModel(history, exobiology);
        Firsts = new FirstsViewModel(history, log, exobiology);
        Sales = new SalesViewModel(log);
        Lost = new LostViewModel(log, history, exobiology);
        Codex = new CodexViewModel(exobiology);
        Tabs =
        [
            new(UnsoldTab, "Unsold data", "Cartographic data and exobiology you have not sold yet, per system and body.", Select),
            new(FirstsTab, "Firsts", "Every body you were first to discover, map or set foot on.", Select),
            new(SalesTab, "Sales", "Every sale to Universal Cartographics and Vista Genomics, and what it paid.", Select),
            new(LostTab, "Lost", "Every time you died, and the unsold data that went with the ship.", Select),
            new(CodexTab, "Codex", "Everything you have logged in the codex, and what was new to it.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Discoveries));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public UnsoldViewModel Unsold { get; }
    public FirstsViewModel Firsts { get; }
    public SalesViewModel Sales { get; }
    public LostViewModel Lost { get; }
    public CodexViewModel Codex { get; }

    public bool IsUnsoldTab => _tab.Key == UnsoldTab;
    public bool IsFirstsTab => _tab.Key == FirstsTab;
    public bool IsSalesTab => _tab.Key == SalesTab;
    public bool IsLostTab => _tab.Key == LostTab;
    public bool IsCodexTab => _tab.Key == CodexTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsUnsoldTab));
        OnPropertyChanged(nameof(IsFirstsTab));
        OnPropertyChanged(nameof(IsSalesTab));
        OnPropertyChanged(nameof(IsLostTab));
        OnPropertyChanged(nameof(IsCodexTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Discoveries)] = tab.Key;
        _settings.Save();
    }
}
