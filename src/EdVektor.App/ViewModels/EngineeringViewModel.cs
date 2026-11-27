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
        Material = new MaterialTabViewModel(engineering);
        Engineers = new EngineersTabViewModel(engineering);
        Gear = new GearTabViewModel(engineering);
        Synthesis = new SynthesisTabViewModel(engineering);
        Tabs =
        [
            new(BlueprintTab, "Blueprint", "Plan blueprints for your modules: what they take, who makes them, and what to collect or trade for.", Select),
            new(MaterialTab, "Material", "Every material by kind and trader family, against what the ship can hold.", Select),
            new(EngineersTab, "Engineers", "Where the engineers are, what they make and how far you have come with each.", Select),
            new(GearTab, "Gear", "Suits and hand weapons: grade upgrades and engineer modifications, against your ship locker.", Select),
            new(SynthesisTab, "Synthesis", "Every synthesis recipe, and how many of each you can make from what you hold.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Engineering));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public BlueprintPlannerViewModel Blueprint { get; }

    public MaterialTabViewModel Material { get; }
    public EngineersTabViewModel Engineers { get; }
    public GearTabViewModel Gear { get; }
    public SynthesisTabViewModel Synthesis { get; }

    public bool IsBlueprintTab => _tab.Key == BlueprintTab;
    public bool IsMaterialTab => _tab.Key == MaterialTab;
    public bool IsEngineersTab => _tab.Key == EngineersTab;
    public bool IsGearTab => _tab.Key == GearTab;
    public bool IsSynthesisTab => _tab.Key == SynthesisTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsBlueprintTab));
        OnPropertyChanged(nameof(IsMaterialTab));
        OnPropertyChanged(nameof(IsEngineersTab));
        OnPropertyChanged(nameof(IsGearTab));
        OnPropertyChanged(nameof(IsSynthesisTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Engineering)] = tab.Key;
        _settings.Save();
    }
}
