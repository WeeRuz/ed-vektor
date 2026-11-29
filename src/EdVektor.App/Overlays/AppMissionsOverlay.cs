using System.Globalization;
using Avalonia;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Services.AppMissions;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the Vektor Missions overlay shows: the Vektor Missions you took (Accolades › Active Vektor Missions), the closest
/// deadline first, each with its objectives and how far along, the time left and the points. The same cards as the
/// page (<see cref="MissionCardViewModel"/> on <see cref="AppMissionService"/>), rebuilt only when the board changes
/// and their clocks moved on by its tick. Layout: Overlays/Layouts/app-missions.axaml.
/// </summary>
public sealed class AppMissionsOverlay : ObservableObject
{
    public const string Key = "app-missions";

    public static readonly OverlayDefinition Definition = new(Key, "Vektor Missions",
        "The Vektor Missions you took: each objective and how far along, the time left and the points.",
        "app-missions.axaml", new Point(0.03, 0.40), IconKey: "Icon.AppMissions",
        DefaultModes:
        [
            EdVektor.Journal.GameMode.Docked, EdVektor.Journal.GameMode.Space, EdVektor.Journal.GameMode.Supercruise,
            EdVektor.Journal.GameMode.Planet, EdVektor.Journal.GameMode.GalaxyMap, EdVektor.Journal.GameMode.SystemMap,
            EdVektor.Journal.GameMode.Fss, EdVektor.Journal.GameMode.Dss,
        ],
        IsEmpty: d => ((AppMissionsOverlay)d).HasNoMissions, HidesWhenEmpty: true);

    private readonly AppMissionService _missions;

    public AppMissionsOverlay(AppMissionService missions)
    {
        _missions = missions;
        missions.Changed += Rebuild;
        missions.Clock += () =>
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var m in Missions) m.Refresh(now);
        };
        Rebuild();
    }

    public IReadOnlyList<MissionCardViewModel> Missions { get; private set; } = [];
    public bool HasMissions => Missions.Count > 0;
    public bool HasNoMissions => Missions.Count == 0;

    public string EmptyText => _missions.IsReady ? "No Vektor Missions taken" : "Reading the journal…";

    /// <summary>"2 OF 3".</summary>
    public string CountText => $"{Missions.Count} OF {MissionBoard.MaxActive}";

    /// <summary>"1,240 points".</summary>
    public string PointsText => _missions.Board.State.Points.ToString("#,0", CultureInfo.InvariantCulture) + " points";

    private void Rebuild()
    {
        Missions = [.. _missions.Board.State.Active
            .OrderBy(m => m.Deadline ?? DateTimeOffset.MaxValue)
            .Select(m => new MissionCardViewModel(m, null, null, null))];
        foreach (var n in new[] { nameof(Missions), nameof(HasMissions), nameof(HasNoMissions), nameof(EmptyText), nameof(CountText), nameof(PointsText) })
            OnPropertyChanged(n);
    }
}
