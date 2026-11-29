using Avalonia.Input.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class MainWindow : Window
{
    /// <summary>Below this width the menu folds into an icon rail by itself.</summary>
    private const double NarrowWidth = 1080;

    private bool? _wasNarrow;

    public MainWindow()
    {
        InitializeComponent();

        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaximizeButton.Click += (_, _) => ToggleMaximized();
        CloseButton.Click += (_, _) => Close();
        SwitcherScrim.PointerPressed += (_, _) => Vm?.CloseSwitcher();

        // Tunnel, so shortcuts work even when a text box or button has focus
        // (Ctrl+Tab would otherwise move keyboard focus).
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnMouseNavigate, RoutingStrategies.Tunnel);

        // You touching the window: App Contextuals waits with switching pages until you stop.
        AddHandler(KeyDownEvent, Touched, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, Touched, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, Touched, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, Touched, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void Touched(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) vm.LastInput = DateTime.UtcNow;
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>The loading cover is up (pages are being made under it).</summary>
    public bool IsLoading => Cover.IsVisible;

    /// <summary>Shows a step on the loading cover (0 to 1 done) and waits until it has been drawn.</summary>
    public Task CoverStepAsync(string text, double done)
    {
        CoverStep.Text = text.ToUpperInvariant();
        CoverBar.Width = 380 * Math.Clamp(done, 0, 1);
        return NextFrameAsync();
    }

    /// <summary>Waits until the next frame has been laid out and drawn.</summary>
    public Task NextFrameAsync()
    {
        var drawn = new TaskCompletionSource();
        RequestAnimationFrame(_ => Dispatcher.UIThread.Post(drawn.SetResult, DispatcherPriority.Background));
        return drawn.Task;
    }

    /// <summary>
    /// Makes every page's view under the loading cover and lets each be laid out and drawn once, every tab of it too,
    /// so no page is built the first time it is opened. The open page and tabs are put back as they were.
    /// </summary>
    public async Task PreloadPagesAsync(IReadOnlyList<(string Name, object Page)> pages, double from, double to)
    {
        EdVektor.App.Services.Perf.Quiet = true; // tab switches here are not page loads
        for (var i = 0; i < pages.Count; i++)
        {
            var (name, page) = pages[i];
            await CoverStepAsync("Preparing " + name, from + (to - from) * i / pages.Count);
            using (EdVektor.App.Services.Perf.Activity("Preload: " + name))
            {
                if (Pages.Preload(page) is null) continue;
            }
            await NextFrameAsync();
            if (page is IPageTabs { Tabs.Count: > 1 } tabbed)
            {
                var open = tabbed.Tabs.FirstOrDefault(t => t.IsSelected);
                foreach (var tab in tabbed.Tabs.Where(t => t != open))
                {
                    using (EdVektor.App.Services.Perf.Activity($"Preload: {name} › {tab.Title}")) tab.SelectCommand.Execute(null);
                    await NextFrameAsync();
                }
                open?.SelectCommand.Execute(null);
            }
        }
        Pages.ShowOnlyOpenPage();
        EdVektor.App.Services.Perf.Quiet = false;
    }

    /// <summary>Takes the loading cover away: the app is ready.</summary>
    public void Reveal() => Cover.IsVisible = false;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == WindowStateProperty)
        {
            var maximized = WindowState == WindowState.Maximized;
            MaximizeIcon.Data = (Geometry)this.FindResource(maximized ? "Icon.Restore" : "Icon.Maximize")!;
            ToolTip.SetTip(MaximizeButton, maximized ? "Restore" : "Maximise");
            // A maximised window reaches a little past the screen edges; keep content inside.
            Root.Margin = maximized ? OffScreenMargin : default;
        }
        else if (change.Property == ClientSizeProperty && Vm is { } vm)
        {
            // Fold the menu when the window becomes narrow and unfold it when it becomes wide again.
            // Only on crossing the limit, so a manual toggle is respected until the next crossing.
            var narrow = ClientSize.Width < NarrowWidth;
            if (narrow != _wasNarrow) vm.SidebarCollapsed = narrow;
            _wasNarrow = narrow;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Vm is { } vm)
        {
            vm.Routes.CopyRequested += async name =>
            {
                if (Clipboard is { } clipboard) await clipboard.SetTextAsync(name);
            };
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.IsSwitcherOpen) && vm.IsSwitcherOpen)
                    // After the panel is laid out; a hidden text box cannot take focus.
                    Dispatcher.UIThread.Post(() => SwitcherBox.Focus(), DispatcherPriority.Loaded);
            };
        }
    }

    private void ToggleMaximized() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || IsLoading) return;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        if (vm.IsSwitcherOpen)
        {
            switch (e.Key)
            {
                case Key.Escape: vm.CloseSwitcher(); break;
                case Key.Down: vm.MoveSwitcherHighlight(+1); break;
                case Key.Up: vm.MoveSwitcherHighlight(-1); break;
                case Key.PageDown: vm.MoveSwitcherHighlight(+5); break;
                case Key.PageUp: vm.MoveSwitcherHighlight(-5); break;
                case Key.Enter: vm.AcceptSwitcher(); break;
                case Key.K or Key.P when ctrl: vm.CloseSwitcher(); break;
                default: return;
            }
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.K or Key.P when ctrl: vm.OpenSwitcher(); break;
            case Key.Tab when ctrl: vm.Step(shift ? -1 : +1); break;
            case Key.PageDown when ctrl: vm.Step(+1); break;
            case Key.PageUp when ctrl: vm.Step(-1); break;
            case Key.B when ctrl: vm.SidebarCollapsed = !vm.SidebarCollapsed; break;
            case Key.Left when alt: vm.GoBack(); break;
            case Key.Right when alt: vm.GoForward(); break;
            case Key.F11: ToggleMaximized(); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>The mouse's back and forward side buttons move through the section history.</summary>
    private void OnMouseNavigate(object? sender, PointerPressedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsXButton1Pressed) { vm.GoBack(); e.Handled = true; }
        else if (props.IsXButton2Pressed) { vm.GoForward(); e.Handled = true; }
    }
}
