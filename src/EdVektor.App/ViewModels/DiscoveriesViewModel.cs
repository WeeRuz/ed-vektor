using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>Commander › Discoveries and its tabs: Unsold data and Codex.</summary>
public sealed class DiscoveriesViewModel : ObservableObject, IPageTabs
{
    public const string UnsoldTab = "unsold";
    public const string CodexTab = "codex";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public DiscoveriesViewModel(ExplorationHistoryService history, ExobiologyService exobiology, SettingsStore? settings = null)
    {
        _settings = settings;
        Unsold = new UnsoldViewModel(history, exobiology);
        Codex = new CodexViewModel(exobiology);
        Tabs =
        [
            new(UnsoldTab, "Unsold data", "Cartographic data and exobiology you have not sold yet, per system and body.", Select),
            new(CodexTab, "Codex", "Everything you have logged in the codex, and what was new to it.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Discoveries));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public UnsoldViewModel Unsold { get; }
    public CodexViewModel Codex { get; }

    public bool IsUnsoldTab => _tab.Key == UnsoldTab;
    public bool IsCodexTab => _tab.Key == CodexTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsUnsoldTab));
        OnPropertyChanged(nameof(IsCodexTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Discoveries)] = tab.Key;
        _settings.Save();
    }
}
