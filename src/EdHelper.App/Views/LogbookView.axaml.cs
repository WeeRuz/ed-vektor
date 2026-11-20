using Avalonia.Controls;
using Avalonia.Input.Platform;
using EdHelper.App.ViewModels;

namespace EdHelper.App.Views;

public partial class LogbookView : UserControl
{
    public LogbookView()
    {
        InitializeComponent();
        CopyJsonButton.Click += async (_, _) =>
        {
            if (DataContext is LogbookViewModel { SelectedJson: { } json } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(json);
        };
    }
}
