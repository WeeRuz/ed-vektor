using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>Commander › Engineering and its tabs: Blueprint, Material, Engineers, Gear and Synthesis.</summary>
public sealed class EngineeringViewModel : ObservableObject, IPageTabs
{
    public const string BlueprintTab = "blueprint";
    public const string MaterialTab = "material";
    public const string EngineersTab = "engineers";
    public const string GearTab = "gear";
    public const string SynthesisTab = "synthesis";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public EngineeringViewModel(EngineeringService engineering, SettingsStore? settings = null)
    {
        _settings = settings;
        Blueprint = new BlueprintPlannerViewModel(engineering);
        Tabs =
        [
            new(BlueprintTab, "Blueprint", "Plan blueprints for your modules: what they take, who makes them, and what to collect or trade for.", Select),
            new(MaterialTab, "Material", "Every material you hold, against what the ship can carry.", Select),
            new(EngineersTab, "Engineers", "Where the engineers are, what they make and how far you have come with each.", Select),
            new(GearTab, "Gear", "Suit and weapon upgrades and modifications for on foot.", Select),
            new(SynthesisTab, "Synthesis", "Ammunition, fuel and repairs you can make from materials.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Engineering));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public BlueprintPlannerViewModel Blueprint { get; }

    public bool IsBlueprintTab => _tab.Key == BlueprintTab;

    /// <summary>A tab that is not built yet.</summary>
    public bool IsComingTab => _tab.Key != BlueprintTab;
    public string ComingTitle => _tab.Title;
    public string ComingSummary => _tab.Summary;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsBlueprintTab));
        OnPropertyChanged(nameof(IsComingTab));
        OnPropertyChanged(nameof(ComingTitle));
        OnPropertyChanged(nameof(ComingSummary));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Engineering)] = tab.Key;
        _settings.Save();
    }
}
