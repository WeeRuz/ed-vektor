using EdVektor.App.ViewModels;

namespace EdVektor.App.Services;

/// <summary>How a system's bodies are drawn on Exploration and Body. Chosen in Settings.</summary>
public enum SystemViewStyle
{
    /// <summary>One strip: a column per star and per planet, moons under their planet.</summary>
    Strip,

    /// <summary>A row per star with its planets; rings down the side join stars that circle each other.</summary>
    Rows,

    /// <summary>Seen from above: every body on its orbit, where it is now. Not to scale.</summary>
    Orrery,
}

/// <summary>The chosen system view, shared by the pages that draw a system; saved with the settings.</summary>
public sealed class SystemViewOption : ObservableObject
{
    private readonly SettingsStore? _settings;
    private SystemViewStyle _style;

    public SystemViewOption(SettingsStore? settings = null)
    {
        _settings = settings;
        _style = Enum.TryParse<SystemViewStyle>(settings?.Current.SystemView, out var s) ? s : SystemViewStyle.Strip;
        if (settings?.Current.HighValue is > 0 and var v) HighValueAt = v;
    }

    /// <summary>The threshold every system view reads (one for the whole app, like the setting).</summary>
    public static long HighValueAt { get; private set; } = DefaultHighValue;

    public const long DefaultHighValue = 1_000_000;

    /// <summary>The thresholds Settings offers.</summary>
    public static IReadOnlyList<long> HighValueChoices { get; } = [500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000];

    /// <summary>A body worth this much in all (scan, mapping, exobiology) is high value: a gold ring, a gold name.</summary>
    public long HighValue
    {
        get => HighValueAt;
        set
        {
            if (value <= 0 || value == HighValueAt) return;
            HighValueAt = value;
            OnPropertyChanged();
            if (_settings is null) return;
            _settings.Current.HighValue = value;
            _settings.Save();
        }
    }

    public SystemViewStyle Style
    {
        get => _style;
        set
        {
            if (!Set(ref _style, value)) return;
            OnPropertyChanged(nameof(IsStrip));
            OnPropertyChanged(nameof(IsRows));
            OnPropertyChanged(nameof(IsOrrery));
            if (_settings is null) return;
            _settings.Current.SystemView = value.ToString();
            _settings.Save();
        }
    }

    public bool IsStrip => Style == SystemViewStyle.Strip;
    public bool IsRows => Style == SystemViewStyle.Rows;
    public bool IsOrrery => Style == SystemViewStyle.Orrery;
}
