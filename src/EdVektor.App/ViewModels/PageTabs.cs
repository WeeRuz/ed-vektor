using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>A section with pages of its own (tabs inside the section). The main window draws the tabs.</summary>
public interface IPageTabs
{
    IReadOnlyList<PageTabViewModel> Tabs { get; }
}

/// <summary>One page of a section.</summary>
public sealed class PageTabViewModel : ObservableObject
{
    private bool _isSelected;

    public PageTabViewModel(string key, string title, string summary, Action<PageTabViewModel> select)
    {
        Key = key;
        Title = title;
        Summary = summary;
        SelectCommand = new RelayCommand(() =>
        {
            if (IsSelected) { select(this); return; }
            var started = Perf.StartLoad();
            using (Perf.Activity("Open tab " + title)) select(this);
            if (IsSelected) Perf.FinishTabLoad(started, title);
        });
    }

    /// <summary>Stable name, remembered between runs.</summary>
    public string Key { get; }
    public string Title { get; }
    public string Summary { get; }
    public RelayCommand SelectCommand { get; }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}
