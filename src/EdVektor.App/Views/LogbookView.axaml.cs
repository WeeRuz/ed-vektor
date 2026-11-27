using Avalonia.Controls;
using Avalonia.Input.Platform;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class LogbookView : UserControl
{
    public LogbookView()
    {
        InitializeComponent();
        CopyJsonButton.Click += async (_, _) =>
        {
            if (DataContext is LogbookViewModel { SelectedJson: { } json } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                { await clipboard.SetTextAsync(json); Controls.Copy.Flash(CopyJsonButton); }
        };
        CopyFileButton.Click += async (_, _) =>
        {
            if (DataContext is LogbookViewModel { SelectedFile.Content.Json: { Length: > 0 } json } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                { await clipboard.SetTextAsync(json); Controls.Copy.Flash(CopyFileButton); }
        };
    }
}
