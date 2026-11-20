using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using EdHelper.App.ViewModels;

namespace EdHelper.App.Views;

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
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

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
        if (Vm is not { } vm) return;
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
