using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>Commander › Factions and its tabs: Current system, BGS work, Powerplay and Reputation.</summary>
public sealed class FactionsViewModel : ObservableObject, IPageTabs
{
    public const string SystemTab = "system";
    public const string WorkTab = "work";
    public const string PowerplayTab = "powerplay";
    public const string ReputationTab = "reputation";

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    public FactionsViewModel(FactionsService factions, SettingsStore? settings = null)
    {
        _settings = settings;
        var prefs = FactionsPrefs.Load();
        System = new FactionSystemViewModel(factions);
        Work = new BgsWorkViewModel(factions, prefs);
        Powerplay = new PowerplayViewModel(factions);
        Reputation = new ReputationViewModel(factions, prefs);
        Tabs =
        [
            new(SystemTab, "Current system", "The factions of the system you are in: influence, states, wars and elections, and its Powerplay.", Select),
            new(WorkTab, "BGS work", "What you have done for each faction, per system: missions, bounties, bonds, trade and data.", Select),
            new(PowerplayTab, "Powerplay", "Your power, rank and merits, per day and per system.", Select),
            new(ReputationTab, "Reputation", "Where you stand with the superpowers and every faction you have met.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Bgs));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public FactionSystemViewModel System { get; }
    public BgsWorkViewModel Work { get; }
    public PowerplayViewModel Powerplay { get; }
    public ReputationViewModel Reputation { get; }

    public bool IsSystemTab => _tab.Key == SystemTab;
    public bool IsWorkTab => _tab.Key == WorkTab;
    public bool IsPowerplayTab => _tab.Key == PowerplayTab;
    public bool IsReputationTab => _tab.Key == ReputationTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsSystemTab));
        OnPropertyChanged(nameof(IsWorkTab));
        OnPropertyChanged(nameof(IsPowerplayTab));
        OnPropertyChanged(nameof(IsReputationTab));
        if (tab.Key == WorkTab) Work.RefreshPeriod();
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Bgs)] = tab.Key;
        _settings.Save();
    }
}

/// <summary>The choices on the Factions page, kept in factions.json.</summary>
public sealed class FactionsPrefs
{
    private const string StateFile = "factions.json";

    public BgsPeriod Period { get; set; } = BgsPeriod.SinceTick;

    /// <summary>The hour (UTC) of the daily BGS tick, for "Since the tick".</summary>
    public int TickHourUtc { get; set; } = 13;

    public ReputationSort RepSort { get; set; } = ReputationSort.Reputation;
    public ReputationFilter RepFilter { get; set; } = ReputationFilter.All;

    public static FactionsPrefs Load()
    {
        var p = SavedState.Load<FactionsPrefs>(StateFile) ?? new FactionsPrefs();
        p.TickHourUtc = Math.Clamp(p.TickHourUtc, 0, 23);
        return p;
    }

    public void Save() => SavedState.Save(StateFile, this);
}
