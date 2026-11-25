using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Metadata;

namespace EdVektor.App.Controls;

/// <summary>
/// A page template that builds its view once per view model and hands back the same view on every later visit. Pages
/// that draw whole systems (the orrery, the strip, the body list) then come back at once, as you left them (zoom,
/// scroll and selection kept), instead of being built and laid out again on every visit.
/// </summary>
public sealed class CachedViewTemplate : IDataTemplate
{
    private readonly ConditionalWeakTable<object, Control> _views = new();

    /// <summary>The view model type this template shows.</summary>
    [DataType]
    public Type? DataType { get; set; }

    /// <summary>The view to build for it (a control with a parameterless constructor).</summary>
    public Type? ViewType { get; set; }

    public bool Match(object? data) => data is not null && DataType?.IsInstanceOfType(data) == true;

    public Control? Build(object? param)
    {
        if (param is null || ViewType is null) return null;
        if (_views.TryGetValue(param, out var view))
        {
            // A control can only have one parent: should it still be shown somewhere else, build another.
            return view.Parent is null ? view : Fresh(param);
        }
        return Fresh(param);
    }

    private Control Fresh(object param)
    {
        var view = (Control)Activator.CreateInstance(ViewType!)!;
        _views.AddOrUpdate(param, view);
        return view;
    }
}
