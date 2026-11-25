namespace EdVektor.App.ViewModels;

/// <summary>One segment of a switch (filter or order), optionally with how many it holds.</summary>
public sealed class SegmentChoice(string label, Func<bool> isActive, Action select) : ObservableObject
{
    public int? Count { get; set; }
    public string Label => Count is { } n ? $"{label} {n:#,0}" : label;
    public bool IsActive => isActive();
    public RelayCommand SelectCommand { get; } = new(select);

    public void Refresh()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(IsActive));
    }
}
