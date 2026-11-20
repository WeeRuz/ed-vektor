using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using EdHelper.App.ViewModels;

namespace EdHelper.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        BrowseButton.Click += OnBrowse;
        FolderBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && DataContext is SettingsViewModel vm) vm.ApplyCommand.Execute(null);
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
