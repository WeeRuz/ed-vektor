using Avalonia;

namespace EdVektor.App.Overlays;

/// <summary>
/// The To-do overlay: what is left to do in the system you are in, as on Scanners › Exploration › To-do (the same
/// <see cref="ViewModels.TodoViewModel"/>, most valuable first): planets to map and biology to sample, with what
/// each is worth in all and a rough trip time, and how many bodies the FSS has left. Layout: Overlays/Layouts/todo.axaml.
/// </summary>
public static class TodoOverlay
{
    public const string Key = "todo";

    public static readonly OverlayDefinition Definition = new(Key, "To-do",
        "What is left to do in the system: planets to map and biology to sample, with what each is worth in all (most valuable first) and a rough trip time.",
        "todo.axaml", new Point(0.03, 0.80), IconKey: "Icon.Exploration",
        DefaultModes: [EdVektor.Journal.GameMode.Space, EdVektor.Journal.GameMode.Supercruise, EdVektor.Journal.GameMode.Planet, EdVektor.Journal.GameMode.SystemMap, EdVektor.Journal.GameMode.Fss],
        IsEmpty: d => ((ViewModels.TodoViewModel)d).HasNoShown, HidesWhenEmpty: true);
}
