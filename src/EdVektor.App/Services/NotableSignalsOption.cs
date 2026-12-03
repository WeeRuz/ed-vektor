using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// Which signal groups count as notable, one choice for the whole app (Settings › Notable signals), saved with the
/// settings. The Notable signals overlay lists the space signals of those groups.
/// </summary>
public sealed class NotableSignalsOption
{
    /// <summary>The groups that are notable until you choose: what an explorer goes out of their way for.</summary>
    public static readonly IReadOnlyList<string> Defaults =
    [
        nameof(SignalCategory.Phenomenon), nameof(SignalCategory.TouristBeacon), nameof(SignalCategory.Megaship),
        nameof(SignalCategory.Installation), nameof(SignalCategory.Uss),
    ];

    private readonly SettingsStore? _settings;
    private readonly HashSet<SignalCategory> _on = [];

    public NotableSignalsOption(SettingsStore? settings = null)
    {
        _settings = settings;
        foreach (var name in settings?.Current.NotableSignals ?? [.. Defaults])
            if (Enum.TryParse<SignalCategory>(name, out var c)) _on.Add(c);
        Choices = [.. SignalCategories.All.Select(c => new NotableSignalChoice(c, this))];
    }

    /// <summary>One switch per group, for the settings card.</summary>
    public IReadOnlyList<NotableSignalChoice> Choices { get; }

    /// <summary>A switch was flipped.</summary>
    public event Action? Changed;

    public bool IsNotable(SignalCategory category) => _on.Contains(category);

    internal void Set(SignalCategory category, bool on)
    {
        if (!(on ? _on.Add(category) : _on.Remove(category))) return;
        if (_settings is not null)
        {
            _settings.Current.NotableSignals = [.. SignalCategories.All.Where(_on.Contains).Select(c => c.ToString())];
            _settings.Save();
        }
        Perf.Raise(Changed, "NotableSignalsOption");
    }
}

/// <summary>The switch for one signal group in Settings › Notable signals.</summary>
public sealed class NotableSignalChoice(SignalCategory category, NotableSignalsOption owner) : ObservableObject
{
    public SignalCategory Category { get; } = category;
    public string Label { get; } = SignalCategories.Plural(category);

    public bool IsOn
    {
        get => owner.IsNotable(Category);
        set
        {
            if (value == IsOn) return;
            owner.Set(Category, value);
            OnPropertyChanged();
        }
    }
}
