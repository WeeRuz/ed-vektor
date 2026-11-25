using System.Globalization;
using EdVektor.App.Controls;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Exobiology → Sampling: the plant you are sampling, how many samples are in, and the radar that shows how far you
/// are from the earlier samples against the colony range, so you know when the next one counts.
/// </summary>
public sealed class SamplingViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly SamplingService _sampling;
    private readonly CurrentSystemService _system;

    public SamplingViewModel(SamplingService sampling, CurrentSystemService system)
    {
        _sampling = sampling;
        _system = system;
        sampling.Changed += RaiseAll;
        sampling.Moved += RaiseMoved;
        system.Changed += RaiseAll;
    }

    private SampleInProgress? Cur => _sampling.Current;

    public bool HasSample => Cur is not null;
    public bool HasNoSample => Cur is null;

    public string Species => Cur?.Species ?? "";
    public string ColourText => Cur?.Colour is { } c ? c : "";
    public bool HasColour => ColourText.Length > 0;

    private ScannedBody? Body =>
        Cur is { BodyId: { } id } c && _system.Current is { } s && s.Address == c.SystemAddress && s.Bodies.TryGetValue((int)id, out var b) ? b : null;

    public string BodyText => Body?.Name ?? (Cur?.BodyId is { } id ? $"Body {id}" : "");

    public bool IsFirstFootfall => Body?.WasFootfalled == false;

    public string ValueText => Cur?.BaseValue is { } v ? Format.Credits(v * (IsFirstFootfall ? 5 : 1)) : "";
    public string ValueTip => IsFirstFootfall ? "With the first footfall bonus (×5)" : "Base value";

    public int Stage => Cur?.Stage ?? 0;
    public bool Sample1 => Stage >= 1;
    public bool Sample2 => Stage >= 2;
    public bool Sample3 => Stage >= 3;
    public bool IsComplete => Cur?.Complete == true;
    public bool IsOpen => Cur is { Complete: false };
    public string StageText => IsComplete ? "Analysed" : $"Sample {Stage} of 3";

    public double Range => Cur?.ColonyRangeM is { } r and > 0 ? r : 100;
    public string RangeText => Cur?.ColonyRangeM is { } r and > 0
        ? $"Colony range {r.ToString("#,0", Inv)} m: the samples must be at least this far apart."
        : "Colony range unknown for this genus.";

    // ---- Where you are ----

    private SurfacePosition? Here =>
        _sampling.Here is { PlanetRadius: > 0 } h && (h.BodyName is null || Body is null || string.Equals(h.BodyName, Body.Name, StringComparison.OrdinalIgnoreCase)) ? h : null;

    private double? Nearest => Here is { } h && Cur is { } c ? c.NearestM(h, h.PlanetRadius!.Value) : null;

    /// <summary>You are on the surface and earlier samples have places: the radar can be drawn.</summary>
    public bool HasRadar => IsOpen && Here is not null && Cur!.Points.Count > 0;

    /// <summary>Why there is no radar while sampling.</summary>
    public string NoRadarText => !IsOpen || HasRadar ? "" :
        Here is null ? "Your position shows up once you are on the surface of the planet." :
        "The places of earlier samples are only known for samples taken while ED Vektor runs.";
    public bool HasNoRadarText => NoRadarText.Length > 0;

    public bool IsFarEnough => Nearest is not { } d || d >= Range;
    public bool IsTooClose => !IsFarEnough;

    public string DistanceText => Nearest is { } d
        ? d.ToString("#,0", Inv) + " m" + (IsFarEnough ? "  ·  OK to sample" : "  ·  too close")
        : "";

    public string MoveText => Nearest is { } d && d < Range
        ? $"Move another {Math.Ceiling(Range - d).ToString("#,0", Inv)} m away from the nearest sample."
        : "";
    public bool HasMoveText => MoveText.Length > 0;

    public IReadOnlyList<RadarMark> Marks
    {
        get
        {
            if (Here is not { } h || Cur is not { } c) return [];
            var radius = h.PlanetRadius!.Value;
            return [.. c.Points.Select((p, i) =>
            {
                var (right, ahead) = Surface.Offset(h, p, radius, h.Heading ?? 0);
                return new RadarMark(i + 1, right, ahead, Surface.Distance(p, h.Latitude, h.Longitude, radius) < Range);
            })];
        }
    }

    private void RaiseMoved()
    {
        foreach (var n in new[] { nameof(HasRadar), nameof(NoRadarText), nameof(HasNoRadarText), nameof(IsFarEnough), nameof(IsTooClose),
                     nameof(DistanceText), nameof(MoveText), nameof(HasMoveText), nameof(Marks) })
            OnPropertyChanged(n);
    }

    private void RaiseAll()
    {
        foreach (var n in new[] { nameof(HasSample), nameof(HasNoSample), nameof(Species), nameof(ColourText), nameof(HasColour), nameof(BodyText),
                     nameof(IsFirstFootfall), nameof(ValueText), nameof(ValueTip), nameof(Stage), nameof(Sample1), nameof(Sample2), nameof(Sample3),
                     nameof(IsComplete), nameof(IsOpen), nameof(StageText), nameof(Range), nameof(RangeText) })
            OnPropertyChanged(n);
        RaiseMoved();
    }
}
