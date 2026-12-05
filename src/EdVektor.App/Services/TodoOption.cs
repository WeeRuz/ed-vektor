using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// What the To-do list counts as left to do, one choice for the whole app (Settings › To-do), saved with the settings:
/// mapping, biology and the other signals on a body.
/// </summary>
public sealed class TodoOption : ObservableObject
{
    private readonly SettingsStore? _settings;

    public TodoOption(SettingsStore? settings = null)
    {
        _settings = settings;
        Rules = settings?.Current.Todo ?? new TodoRules();
    }

    public TodoRules Rules { get; }

    /// <summary>A switch was flipped.</summary>
    public event Action? Changed;

    public bool Map { get => Rules.Map; set => Flip(Rules.Map, value, v => Rules.Map = v); }
    public bool Biology { get => Rules.Biology; set => Flip(Rules.Biology, value, v => Rules.Biology = v); }
    public bool Geology { get => Rules.Geology; set => Flip(Rules.Geology, value, v => Rules.Geology = v); }
    public bool Human { get => Rules.Human; set => Flip(Rules.Human, value, v => Rules.Human = v); }
    public bool Thargoid { get => Rules.Thargoid; set => Flip(Rules.Thargoid, value, v => Rules.Thargoid = v); }
    public bool Guardian { get => Rules.Guardian; set => Flip(Rules.Guardian, value, v => Rules.Guardian = v); }
    public bool Other { get => Rules.Other; set => Flip(Rules.Other, value, v => Rules.Other = v); }

    private void Flip(bool old, bool value, Action<bool> set, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (old == value) return;
        set(value);
        OnPropertyChanged(name);
        _settings?.Save();
        Perf.Raise(Changed, "TodoOption");
    }
}
