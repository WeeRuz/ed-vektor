using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>The Exobiology page and its tabs: Prediction, Sampling, Find planets and Exo-Stats. (Codex lives under Commander › Discoveries.)</summary>
public sealed class ExobiologyViewModel : ObservableObject, IPageTabs
{
    public const string PredictionTab = "prediction";
    public const string StatisticsTab = "statistics";
    public const string FindTab = "find";
    public const string SamplingTab = "sampling";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public ExobiologyViewModel(ExobiologyService exobiology, CurrentSystemService system, SettingsStore? settings = null,
        Action<int>? openBody = null, FindPlanetsViewModel? find = null, SamplingViewModel? sampling = null)
    {
        _settings = settings;
        Prediction = new BioPredictionViewModel(system, openBody);
        Find = find;
        Sampling = sampling;
        Statistics = new BioStatisticsViewModel(exobiology);
        Tabs =
        [
            new(PredictionTab, "Prediction", "Which species the bodies of this system probably carry, and what they are worth.", Select),
            .. sampling is null ? Array.Empty<PageTabViewModel>() :
                [new(SamplingTab, "Sampling", "The plant you are sampling, and a radar of how far you are from the earlier samples.", Select)],
            .. find is null ? Array.Empty<PageTabViewModel>() :
                [new(FindTab, "Find planets", "Planets worth a trip for their species, found on Spansh.", Select)],
            new(StatisticsTab, "Exo-Stats", "Every species you have analysed, what it paid and what is still to find.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Exobiology));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public BioPredictionViewModel Prediction { get; }
    public FindPlanetsViewModel? Find { get; }
    public SamplingViewModel? Sampling { get; }
    public BioStatisticsViewModel Statistics { get; }

    public bool IsPredictionTab => _tab.Key == PredictionTab;
    public bool IsFindTab => _tab.Key == FindTab;
    public bool IsSamplingTab => _tab.Key == SamplingTab;
    public bool IsStatisticsTab => _tab.Key == StatisticsTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsPredictionTab));
        OnPropertyChanged(nameof(IsFindTab));
        OnPropertyChanged(nameof(IsSamplingTab));
        OnPropertyChanged(nameof(IsStatisticsTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Exobiology)] = tab.Key;
        _settings.Save();
    }
}
