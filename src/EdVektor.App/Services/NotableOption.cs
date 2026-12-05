using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// The notable body rules, one set for the whole app (Settings › Notable bodies), saved with the settings. Each switch
/// says whether that kind of body counts as notable.
/// </summary>
public sealed class NotableOption : ObservableObject
{
    private readonly SettingsStore? _settings;

    public NotableOption(SettingsStore? settings = null)
    {
        _settings = settings;
        Rules = settings?.Current.Notable ?? new NotableRules();
    }

    public NotableRules Rules { get; }

    /// <summary>A switch was flipped.</summary>
    public event Action? Changed;

    public bool HighValue { get => Rules.HighValue; set => Flip(Rules.HighValue, value, v => Rules.HighValue = v); }
    public bool EarthLike { get => Rules.EarthLike; set => Flip(Rules.EarthLike, value, v => Rules.EarthLike = v); }
    public bool WaterWorld { get => Rules.WaterWorld; set => Flip(Rules.WaterWorld, value, v => Rules.WaterWorld = v); }
    public bool AmmoniaWorld { get => Rules.AmmoniaWorld; set => Flip(Rules.AmmoniaWorld, value, v => Rules.AmmoniaWorld = v); }
    public bool Terraformable { get => Rules.Terraformable; set => Flip(Rules.Terraformable, value, v => Rules.Terraformable = v); }
    public bool GasGiantLife { get => Rules.GasGiantLife; set => Flip(Rules.GasGiantLife, value, v => Rules.GasGiantLife = v); }
    public bool BioSignals { get => Rules.BioSignals; set => Flip(Rules.BioSignals, value, v => Rules.BioSignals = v); }
    public bool BlackHole { get => Rules.BlackHole; set => Flip(Rules.BlackHole, value, v => Rules.BlackHole = v); }
    public bool NeutronStar { get => Rules.NeutronStar; set => Flip(Rules.NeutronStar, value, v => Rules.NeutronStar = v); }
    public bool WhiteDwarf { get => Rules.WhiteDwarf; set => Flip(Rules.WhiteDwarf, value, v => Rules.WhiteDwarf = v); }
    public bool WolfRayet { get => Rules.WolfRayet; set => Flip(Rules.WolfRayet, value, v => Rules.WolfRayet = v); }
    public bool HideWhenDone { get => Rules.HideWhenDone; set => Flip(Rules.HideWhenDone, value, v => Rules.HideWhenDone = v); }

    private void Flip(bool old, bool value, Action<bool> set, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (old == value) return;
        set(value);
        OnPropertyChanged(name);
        _settings?.Save();
        Perf.Raise(Changed, "NotableOption");
    }
}
