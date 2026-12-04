using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Services.Accolades;

namespace EdVektor.App.ViewModels;

/// <summary>Which body records the Bodies tab shows.</summary>
public enum RecordBodies { Planets, Stars }

/// <summary>
/// Accolades › Personal Records and its tabs: Milestones (every milestone's five tiers), Rare finds (made and still to make), Bodies (the
/// records of each planet class and star type) and Feats (travel, landings and exobiology, with the totals). The tab,
/// Planets or Stars and the chosen class are saved between runs.
/// </summary>
public sealed class PersonalRecordsViewModel : ObservableObject, IPageTabs
{
    public const string MilestonesTab = "milestones", FindsTab = "finds", BodiesTab = "bodies", FeatsTab = "feats";
    private const string StateFile = "personal-records.json";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly AccoladeService _accolades;
    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;
    private RecordBodies _bodies;
    private string? _class;
    private RecordClassRow? _selected;
    private bool _filling;

    public PersonalRecordsViewModel(AccoladeService accolades, SettingsStore? settings = null)
    {
        _accolades = accolades;
        _settings = settings;
        var saved = SavedState.Load<Saved>(StateFile);
        _bodies = saved?.Bodies ?? RecordBodies.Planets;
        _class = saved?.Class;
        Tabs =
        [
            new(MilestonesTab, "Milestones", "Counts with five tiers each: jumps, bodies scanned, Earth-like worlds, species and more.", Select),
            new(FindsTab, "Rare finds", "Rare things to find once: the ones you have made and the ones still waiting.", Select),
            new(BodiesTab, "Bodies", "The largest, smallest, hottest, coldest… body of every planet class and star type you have scanned.", Select),
            new(FeatsTab, "Feats", "Records of travel, landings and exobiology, with your running totals.", Select),
        ];
        var tab = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.PersonalRecords));
        _tab = Tabs.FirstOrDefault(t => t.Key == tab) ?? Tabs[0];
        _tab.IsSelected = true;
        BodyChoices =
        [
            new("Planets", () => Bodies == RecordBodies.Planets, () => Bodies = RecordBodies.Planets),
            new("Stars", () => Bodies == RecordBodies.Stars, () => Bodies = RecordBodies.Stars),
        ];
        accolades.Changed += Rebuild;
        Rebuild();
    }

    private sealed record Saved(RecordBodies Bodies, string? Class);

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public bool IsMilestonesTab => _tab.Key == MilestonesTab;
    public bool IsFindsTab => _tab.Key == FindsTab;
    public bool IsBodiesTab => _tab.Key == BodiesTab;
    public bool IsFeatsTab => _tab.Key == FeatsTab;

    public bool IsLoading => !_accolades.IsReady;

    // ---- Milestones ----------------------------------------------------------------------------

    public MilestoneGroupRow? TravelMilestones { get; private set; }
    public MilestoneGroupRow? ExplorationMilestones { get; private set; }
    public MilestoneGroupRow? ExobiologyMilestones { get; private set; }
    public MilestoneGroupRow? EarningsMilestones { get; private set; }

    // ---- Finds ---------------------------------------------------------------------------------

    public ObservableCollection<FindRow> Finds { get; } = [];
    public string FindsSummary { get; private set; } = "";

    // ---- Bodies --------------------------------------------------------------------------------

    public IReadOnlyList<SegmentChoice> BodyChoices { get; }

    public RecordBodies Bodies
    {
        get => _bodies;
        set
        {
            if (!Set(ref _bodies, value)) return;
            foreach (var c in BodyChoices) c.Refresh();
            _class = null;
            Save();
            FillClasses();
        }
    }

    public ObservableCollection<RecordClassRow> Classes { get; } = [];

    public RecordClassRow? SelectedClass
    {
        get => _selected;
        set
        {
            if (value is null && _filling) return;
            if (!Set(ref _selected, value)) return;
            if (value is not null && !_filling)
            {
                _class = value.Class;
                Save();
            }
            FillClassRecords();
        }
    }

    public string SelectedClassTitle => _selected?.Name ?? "";
    public ObservableCollection<BodyRecordRow> ClassRecords { get; } = [];
    public bool HasClasses => !IsLoading && Classes.Count > 0;
    public bool HasNoClasses => !IsLoading && Classes.Count == 0;
    public string NoClassesText => _bodies == RecordBodies.Stars
        ? "No star records yet. Every star you scan sets the records of its type."
        : "No planet records yet. Every planet you scan sets the records of its class.";

    // ---- Feats ---------------------------------------------------------------------------------

    public ObservableCollection<FeatRow> TravelFeats { get; } = [];
    public ObservableCollection<FeatRow> LandingFeats { get; } = [];
    public ObservableCollection<FeatRow> ExobiologyFeats { get; } = [];
    public ObservableCollection<TotalRow> Totals { get; } = [];

    // ---- Building ------------------------------------------------------------------------------

    private void Rebuild()
    {
        using var _ = Perf.Activity("Personal Records rebuild");
        var r = _accolades.Records;
        var seen = _accolades.SeenUntil;

        var rows = Milestones.All.Select(m => new MilestoneRow(m, r)).ToList();

        MilestoneGroupRow GroupOf(MilestoneGroup g) => new(g, [.. rows.Where(m => m.Milestone.Group == g)]);
        TravelMilestones = GroupOf(MilestoneGroup.Travel);
        ExplorationMilestones = GroupOf(MilestoneGroup.Exploration);
        ExobiologyMilestones = GroupOf(MilestoneGroup.Exobiology);
        EarningsMilestones = GroupOf(MilestoneGroup.Earnings);

        Finds.Clear();
        foreach (var f in RecordKinds.Finds) Finds.Add(new FindRow(f, r.Found.GetValueOrDefault(f), seen));
        FindsSummary = $"{r.Found.Count} of {RecordKinds.Finds.Count} made · {AccoladePoints.Find} points each";

        FillClasses();
        FillFeats(r);

        foreach (var name in new[]
        {
            nameof(IsLoading), nameof(FindsSummary), nameof(TravelMilestones), nameof(ExplorationMilestones),
            nameof(ExobiologyMilestones), nameof(EarningsMilestones),
        }) OnPropertyChanged(name);
    }

    private void FillClasses()
    {
        var r = _accolades.Records;
        var stars = _bodies == RecordBodies.Stars;
        var classes = r.Best.Keys.Where(k => IsStarClass(r, k) == stars).Select(k => k.Class).Distinct()
            .Select(c => new RecordClassRow(c, RecordKinds.ClassName(c, stars), r.Best.Count(kv => kv.Key.Class == c), stars))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        _filling = true;
        try
        {
            Classes.Clear();
            foreach (var c in classes) Classes.Add(c);
            var pick = classes.FirstOrDefault(c => c.Class == _class) ?? classes.FirstOrDefault();
            _selected = null;
            SelectedClass = pick;
        }
        finally { _filling = false; }
        if (_selected is null) FillClassRecords();
        OnPropertyChanged(nameof(SelectedClass));
        OnPropertyChanged(nameof(HasClasses));
        OnPropertyChanged(nameof(HasNoClasses));
        OnPropertyChanged(nameof(NoClassesText));
    }

    private static bool IsStarClass(PersonalRecords r, (string Class, BodyStat Stat) key) => r.Best[key].Star;

    private void FillClassRecords()
    {
        ClassRecords.Clear();
        if (_selected is { } c)
        {
            var r = _accolades.Records;
            var star = _bodies == RecordBodies.Stars;
            foreach (var s in RecordKinds.Stats)
                if (r.Best.TryGetValue((c.Class, s), out var rec)) ClassRecords.Add(new BodyRecordRow(s, rec, star));
        }
        OnPropertyChanged(nameof(SelectedClassTitle));
    }

    private void FillFeats(PersonalRecords r)
    {
        TravelFeats.Clear();
        LandingFeats.Clear();
        ExobiologyFeats.Clear();
        foreach (var f in RecordKinds.Feats)
        {
            var row = new FeatRow(f, r.Feats.GetValueOrDefault(f));
            (RecordKinds.GroupOf(f) switch
            {
                FeatGroup.Travel => TravelFeats,
                FeatGroup.Landings => LandingFeats,
                _ => ExobiologyFeats,
            }).Add(row);
        }
        var t = r.Totals;
        Totals.Clear();
        static string N(double v) => v.ToString("#,0", Inv);
        foreach (var (label, value) in new[]
        {
            ("Jumps", N(t.Jumps)), ("Light years", N(t.LightYears) + " ly"), ("Neutron boosts", N(t.NeutronBoosts)),
            ("White dwarf boosts", N(t.WhiteDwarfBoosts)), ("FSD injections", N(t.Injections)), ("Fuel scooped", N(t.FuelScooped) + " t"),
            ("Bodies scanned", N(t.BodiesScanned)), ("First discoveries", N(t.FirstDiscoveries)), ("Planets mapped", N(t.PlanetsMapped)),
            ("Efficient maps", N(t.EfficientMaps)), ("Landings", N(t.Landings)), ("First footfalls", N(t.FirstFootfalls)),
            ("Species analysed", N(t.SpeciesAnalysed)), ("Different species", N(t.DistinctSpecies)),
            ("Sold at Vista Genomics", Format.Credits((long)t.BioSold)), ("Exploration data sold", Format.Credits((long)t.DataSold)),
        }) Totals.Add(new TotalRow(label, value));
    }

    private void Save() => SavedState.Save(StateFile, new Saved(_bodies, _class));

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsMilestonesTab));
        OnPropertyChanged(nameof(IsFindsTab));
        OnPropertyChanged(nameof(IsBodiesTab));
        OnPropertyChanged(nameof(IsFeatsTab));
        if (_settings is { } s)
        {
            s.Current.SectionPages[nameof(SectionId.PersonalRecords)] = tab.Key;
            s.Save();
        }
    }
}

/// <summary>One accolade on the timeline.</summary>
public sealed class AccoladeRow(Accolade a, bool isNew)
{
    public Accolade Accolade { get; } = a;
    public bool IsNew { get; } = isNew;
    public string Caption => Accolade.Kind == AccoladeKind.Milestone && Accolade.Tier > 0
        ? "MILESTONE " + Milestones.Roman(Accolade.Tier) : Accolade.Caption;
    public string Title => Accolade.Title;
    public string Detail => Accolade.Detail;
    public string Value => Accolade.Value ?? "";
    public string Was => Accolade.Was ?? "";
    public bool HasWas => Accolade.Was is { Length: > 0 };
    public string PointsText => "+" + Accolade.Points;
    public string TimeText => Accolade.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    public bool IsFind => Accolade.Kind == AccoladeKind.Find;
    public bool IsMilestone => Accolade.Kind == AccoladeKind.Milestone;
    public bool IsRecord => Accolade.Kind == AccoladeKind.Record;
}

/// <summary>One milestone: its tier, the five pips and how far to the next tier.</summary>
public sealed class MilestoneRow
{
    public MilestoneRow(Milestone m, PersonalRecords r)
    {
        Milestone = m;
        Tier = m.TierOf(r.Totals);
        var v = m.Value(r.Totals);
        Pips = [.. Enumerable.Range(1, Milestones.TierCount).Select(t => t <= Tier)];
        IsComplete = Tier >= Milestones.TierCount;
        var from = Tier == 0 ? 0 : m.Tiers[Tier - 1];
        var to = IsComplete ? m.Tiers[^1] : m.Tiers[Tier];
        Progress = IsComplete ? 1 : Math.Clamp((v - from) / (to - from), 0, 1);
        ValueText = m.Unit == " CR" ? Format.CreditsShort((long)v) : RecordKinds.Group(v) + m.Unit;
        NextText = IsComplete ? "All five tiers" : "Tier " + Milestones.Roman(Tier + 1) + " at " + Milestones.Amount(to, m.Unit);
        ReachedText = r.Reached.TryGetValue(m.Key, out var reached) && reached.Tier > 0
            ? "Tier " + Milestones.Roman(reached.Tier) + " on " + reached.Time.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
    }

    public Milestone Milestone { get; }
    public string Title => Milestone.Title;
    public int Tier { get; }
    public string TierText => Tier == 0 ? "—" : Milestones.Roman(Tier);
    public IReadOnlyList<bool> Pips { get; }
    public bool IsComplete { get; }
    public double Progress { get; }
    public string ValueText { get; }
    public string NextText { get; }
    public string ReachedText { get; }
    public bool HasReached => ReachedText.Length > 0;
}

public sealed class MilestoneGroupRow(MilestoneGroup group, IReadOnlyList<MilestoneRow> items)
{
    public string Title => group.ToString();
    public IReadOnlyList<MilestoneRow> Items { get; } = items;
    public string CountText => $"{Items.Sum(i => i.Tier)} of {Items.Count * Milestones.TierCount} tiers";
}

/// <summary>A rare find: made (when, which body) or still locked.</summary>
public sealed class FindRow(RareFind find, FindRecord? made, DateTimeOffset? seen)
{
    public string Title => RecordKinds.Label(find);
    public string About => RecordKinds.About(find);
    public bool IsMade => made is not null;
    public bool IsLocked => made is null;
    public bool IsNew => made is { } m && seen is { } s && m.Time > s;
    public string Body => made?.Body ?? "";
    public string WhenText => made?.Time.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    /// <summary>So rare that explorer groups want to hear about it.</summary>
    public bool IsExtremelyRare => RecordKinds.IsExtremelyRare(find);
    /// <summary>Made and worth reporting: the tile links to the Galactic Exploration Catalog.</summary>
    public bool CanReport => IsMade && IsExtremelyRare;
    public string ReportUrl => RecordKinds.ReportUrl;
}

/// <summary>A planet class or star type in the Bodies list.</summary>
public sealed record RecordClassRow(string Class, string Name, int Count, bool Star)
{
    public string CountText => Count == 1 ? "1 record" : $"{Count} records";
    /// <summary>How rare the planet class is ("Very common" … "Extremely rare"); empty for stars.</summary>
    public string RarityText => !Star && RecordKinds.RarityOf(Class) is { } r ? RecordKinds.Label(r) : "";
    public bool HasRarity => RarityText.Length > 0;
    /// <summary>Rare and rarer: the label shows in gold.</summary>
    public bool IsRare => !Star && RecordKinds.RarityOf(Class) is >= Rarity.Rare;
}

/// <summary>One record of a class.</summary>
public sealed class BodyRecordRow(BodyStat stat, BodyRecord r, bool star)
{
    public string Label => RecordKinds.Label(stat);
    public string ValueText => RecordKinds.Show(stat, r.Value, star);
    public bool IsBeaten => r.Beat is not null;
    public string WasText => r.Beat is { } b ? "was " + RecordKinds.Show(stat, b, star) : "";
    public string Body => r.Body;
    public string WhenText => r.Time.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>One feat: its record, or nothing yet.</summary>
public sealed class FeatRow(Feat feat, FeatRecord? r)
{
    public string Label => RecordKinds.Label(feat);
    public bool HasRecord => r is not null;
    public bool HasNoRecord => r is null;
    public string ValueText => r is null ? "—" : RecordKinds.Show(feat, r.Value);
    public bool IsBeaten => r?.Beat is not null;
    public string What => r?.What ?? "";
    public string WhenText => r?.Time.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
}

public sealed record TotalRow(string Label, string Value);
