using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace OverlayPrototype;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var overlayFile = Path.Combine(OverlayFiles.FindOverlayDir(), "overlay.axaml");
            desktop.MainWindow = new OverlayWindow(overlayFile);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
