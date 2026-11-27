using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace EdVektor.App.Controls;

/// <summary>
/// Shows the open page. Every page's view stays here once made (hidden while another page is open), so going back to a
/// page is only showing it: its controls, styles and layout are already done. <see cref="Preload"/> makes them all at
/// start, behind the loading cover, so even the first visit is quick.
/// </summary>
public sealed class PageHost : Panel
{
    public static readonly StyledProperty<object?> PageProperty =
        AvaloniaProperty.Register<PageHost, object?>(nameof(Page));

    private readonly Dictionary<object, Control> _views = new(ReferenceEqualityComparer.Instance);

    /// <summary>The open page's view model.</summary>
    public object? Page { get => GetValue(PageProperty); set => SetValue(PageProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PageProperty) Show(change.GetNewValue<object?>());
    }

    private void Show(object? page)
    {
        var view = page is null ? null : ViewFor(page);
        foreach (var child in Children) child.IsVisible = child == view;
    }

    /// <summary>Makes the view for this page and puts it in (hidden unless it is the open page).</summary>
    public Control? Preload(object page)
    {
        var view = ViewFor(page);
        if (view is not null) view.IsVisible = true; // laid out and drawn once, under the cover
        return view;
    }

    /// <summary>After preloading: only the open page shows.</summary>
    public void ShowOnlyOpenPage() => Show(Page);

    private Control? ViewFor(object page)
    {
        if (_views.TryGetValue(page, out var view)) return view;
        if (this.FindDataTemplate(page) is not { } template || template.Build(page) is not { } built) return null;
        built.DataContext = page;
        built.IsVisible = false;
        _views[page] = built;
        Children.Add(built);
        return built;
    }
}
