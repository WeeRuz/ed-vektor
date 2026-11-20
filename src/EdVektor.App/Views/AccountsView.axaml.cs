using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class AccountsView : UserControl
{
    public AccountsView()
    {
        InitializeComponent();
        // Enter in a key field saves it.
        EdsmKeyBox.KeyDown += (_, e) => SaveOnEnter(e, vm => vm.EdsmKey);
        InaraKeyBox.KeyDown += (_, e) => SaveOnEnter(e, vm => vm.InaraKey);
    }

    private void SaveOnEnter(KeyEventArgs e, Func<AccountsViewModel, ApiKeyViewModel> key)
    {
        if (e.Key != Key.Enter || DataContext is not AccountsViewModel vm) return;
        key(vm).SaveCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>Opens the button's Tag (a web address) in the browser.</summary>
    private async void OnLink(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string url } || TopLevel.GetTopLevel(this)?.Launcher is not { } launcher) return;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            await launcher.LaunchUriAsync(uri);
    }
}
