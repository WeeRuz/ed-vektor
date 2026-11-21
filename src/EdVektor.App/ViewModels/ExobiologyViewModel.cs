using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>The Exobiology page and its tabs: Prediction, Statistics and Codex.</summary>
public sealed class ExobiologyViewModel : ObservableObject, IPageTabs
{
    public const string PredictionTab = "prediction";
    public const string StatisticsTab = "statistics";
    public const string CodexTab = "codex";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public ExobiologyViewModel(ExobiologyService exobiology, CurrentSystemService system, SettingsStore? settings = null,
        Action<int>? openBody = null)
    {
        _settings = settings;
        Prediction = new BioPredictionViewModel(system, openBody);
        Statistics = new BioStatisticsViewModel(exobiology);
        Codex = new CodexViewModel(exobiology);
        Tabs =
        [
            new(PredictionTab, "Prediction", "Which species the bodies of this system probably carry, and what they are worth.", Select),
            new(StatisticsTab, "Statistics", "Every species you have analysed, what it paid and what is still to find.", Select),
            new(CodexTab, "Codex", "Everything you have logged in the codex, and what was new to it.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Exobiology));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public BioPredictionViewModel Prediction { get; }
    public BioStatisticsViewModel Statistics { get; }
    public CodexViewModel Codex { get; }

    public bool IsPredictionTab => _tab.Key == PredictionTab;
    public bool IsStatisticsTab => _tab.Key == StatisticsTab;
    public bool IsCodexTab => _tab.Key == CodexTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsPredictionTab));
        OnPropertyChanged(nameof(IsStatisticsTab));
        OnPropertyChanged(nameof(IsCodexTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Exobiology)] = tab.Key;
        _settings.Save();
    }
}
