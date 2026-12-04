using Avalonia.Controls;
using Avalonia.Interactivity;

namespace EdVektor.App.Views;

public partial class PersonalRecordsView : UserControl
{
    public PersonalRecordsView() => InitializeComponent();

    /// <summary>Opens the button's Tag (a web address) in the browser.</summary>
    private async void OnLink(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string url } || TopLevel.GetTopLevel(this)?.Launcher is not { } launcher) return;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            await launcher.LaunchUriAsync(uri);
    }
}
