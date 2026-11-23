using Avalonia.Controls;
using Avalonia.Interactivity;

namespace EdVektor.App.Views;

public partial class VoiceSettingsView : UserControl
{
    public VoiceSettingsView()
    {
        InitializeComponent();
        TryOnlineButton.Click += OnOpenLink;
    }

    private async void OnOpenLink(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string url } || TopLevel.GetTopLevel(this)?.Launcher is not { } launcher) return;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            await launcher.LaunchUriAsync(uri);
    }
}
