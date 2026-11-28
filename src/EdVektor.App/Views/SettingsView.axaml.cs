using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        BrowseButton.Click += OnBrowse;
        CopyBugButton.Click += async (_, _) =>
        {
            if (DataContext is SettingsViewModel vm && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            { await clipboard.SetTextAsync(vm.BugReport.IssueText); Controls.Copy.Flash(CopyBugButton); }
        };
        FolderBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && DataContext is SettingsViewModel vm) vm.ApplyCommand.Execute(null);
        };
        // Enter applies the high value amount at once (otherwise it applies when the field loses focus).
        HighValueBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || DataContext is not SettingsViewModel vm) return;
            vm.HighValueText = HighValueBox.Text ?? "";
            HighValueBox.Text = vm.HighValueText;
            e.Handled = true;
        };
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;

        var start = Directory.Exists(vm.FolderInput) ? await storage.TryGetFolderFromPathAsync(vm.FolderInput) : null;
        var picked = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the Elite Dangerous journal folder",
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path) vm.Choose(path);
    }
}
