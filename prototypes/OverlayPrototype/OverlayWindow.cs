using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

namespace OverlayPrototype;

/// <summary>
/// A frameless, transparent, always-on-top window whose content is loaded from an .axaml file
/// at runtime and reloaded whenever the file changes.
///
/// Two modes:
///  - Locked (default): mouse clicks pass through to the game, the window never takes focus.
///  - Edit: the window can be dragged with the mouse; a dashed frame shows its bounds.
/// Toggle with Ctrl+Alt+O (global hotkey, works while the game has focus).
/// </summary>
public sealed class OverlayWindow : Window
{
    private const int HotkeyToggleEdit = 1;
    private const int HotkeyReload = 2;
    private const int HotkeyQuit = 3;

    private readonly string _overlayFile;
    private readonly ContentControl _host = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border _frame;
    private readonly TextBlock _status;
    private readonly DispatcherTimer _reloadDebounce;
    private readonly DispatcherTimer _topmostKeeper;
    private FileSystemWatcher? _watcher;
    private IntPtr _hwnd;
    private bool _editMode;

    public OverlayWindow(string overlayFile)
    {
        _overlayFile = overlayFile;

        Title = "ED Helper overlay";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(80, 80);

        _status = new TextBlock
        {
            FontSize = 11,
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)),
            Padding = new Thickness(6, 3),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 420,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsVisible = false,
        };

        _frame = new Border
        {
            BorderThickness = new Thickness(0),
            BorderBrush = Brushes.Transparent,
            Padding = new Thickness(2),
            Child = new StackPanel { Children = { _host, _status } },
        };
        Content = _frame;

        _reloadDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _reloadDebounce.Tick += (_, _) => { _reloadDebounce.Stop(); LoadOverlay(); };

        // Games (and Windows itself) sometimes push other windows above a topmost one.
        _topmostKeeper = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _topmostKeeper.Tick += (_, _) => ReassertTopmost();

        LoadOverlay();
        WatchOverlayFile();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        if (OperatingSystem.IsWindows() && TryGetPlatformHandle()?.Handle is { } hwnd)
        {
            _hwnd = hwnd;
            Win32Properties.AddWndProcHookCallback(this, WndProcHook);
            RegisterHotkey(HotkeyToggleEdit, 'O', "Ctrl+Alt+O (edit/lås)");
            RegisterHotkey(HotkeyReload, 'R', "Ctrl+Alt+R (ladda om)");
            RegisterHotkey(HotkeyQuit, 'Q', "Ctrl+Alt+Q (avsluta)");
            _topmostKeeper.Start();
        }

        ApplyMode();
    }

    private void RegisterHotkey(int id, char key, string description)
    {
        var ok = Win32.RegisterHotKey(_hwnd, id, Win32.MOD_CONTROL | Win32.MOD_ALT | Win32.MOD_NOREPEAT, key);
        // Fails if another program already owns the same combination.
        Console.WriteLine(ok
            ? $"Snabbtangent registrerad: {description}"
            : $"KUNDE INTE registrera {description}, Win32-fel {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()} (upptagen av annat program?)");
    }

    protected override void OnClosed(EventArgs e)
    {
        _watcher?.Dispose();
        _topmostKeeper.Stop();
        if (_hwnd != IntPtr.Zero)
        {
            Win32.UnregisterHotKey(_hwnd, HotkeyToggleEdit);
            Win32.UnregisterHotKey(_hwnd, HotkeyReload);
            Win32.UnregisterHotKey(_hwnd, HotkeyQuit);
        }
        base.OnClosed(e);
    }

    // --- Edit mode / click-through -------------------------------------------------------------

    private void ToggleEditMode()
    {
        _editMode = !_editMode;
        ApplyMode();
    }

    private void ApplyMode()
    {
        _frame.BorderThickness = new Thickness(_editMode ? 2 : 0);
        _frame.BorderBrush = _editMode
            ? new SolidColorBrush(Color.FromRgb(255, 140, 0))
            : Brushes.Transparent;

        SetClickThrough(!_editMode);
        ShowStatus(_editMode
            ? $"EDIT: dra med musen. Ctrl+Alt+O = lås, Ctrl+Alt+R = ladda om, Ctrl+Alt+Q = avsluta.\n{_overlayFile}\n{DescribeExStyle()}"
            : null);
    }

    private void SetClickThrough(bool enabled)
    {
        if (_hwnd == IntPtr.Zero) return;

        var ex = (long)Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        var wasLayered = (ex & Win32.WS_EX_LAYERED) != 0;

        ex |= Win32.WS_EX_LAYERED | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
        ex = enabled ? ex | Win32.WS_EX_TRANSPARENT : ex & ~Win32.WS_EX_TRANSPARENT;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex));

        // A layered window stays invisible until its attributes are set once.
        // Full opacity here; per-pixel transparency still comes from Avalonia's compositor.
        if (!wasLayered)
            Win32.SetLayeredWindowAttributes(_hwnd, 0, 255, Win32.LWA_ALPHA);

        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_FRAMECHANGED);
    }

    private void ReassertTopmost()
    {
        if (_hwnd != IntPtr.Zero)
            Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    private string DescribeExStyle()
    {
        if (_hwnd == IntPtr.Zero) return "(inte Windows: klick-igenom är avstängt)";
        var ex = (long)Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        return $"ExStyle 0x{ex:X8}, transparens: {ActualTransparencyLevel}";
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_editMode && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_HOTKEY)
        {
            handled = true;
            switch ((int)wParam)
            {
                case HotkeyToggleEdit: ToggleEditMode(); break;
                case HotkeyReload: LoadOverlay(); break;
                case HotkeyQuit:
                    Console.WriteLine("Ctrl+Alt+Q: avslutar.");
                    Close();
                    break;
            }
        }
        return IntPtr.Zero;
    }

    // --- Live reload ---------------------------------------------------------------------------

    private void WatchOverlayFile()
    {
        var dir = Path.GetDirectoryName(_overlayFile);
        if (dir is null || !Directory.Exists(dir)) return;

        _watcher = new FileSystemWatcher(dir)
        {
            Filter = "*.axaml",
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        // Editors often write a file several times per save; debounce on the UI thread.
        FileSystemEventHandler onChange = (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _reloadDebounce.Stop();
            _reloadDebounce.Start();
        });
        _watcher.Changed += onChange;
        _watcher.Created += onChange;
        _watcher.Renamed += (s, e) => onChange(s, e);
    }

    private void LoadOverlay()
    {
        try
        {
            var xaml = ReadShared(_overlayFile);
            var control = AvaloniaRuntimeXamlLoader.Parse<Control>(xaml, typeof(OverlayWindow).Assembly);
            _host.Content = control;
            ShowStatus(_editMode ? $"Laddade om {DateTime.Now:HH:mm:ss}\n{DescribeExStyle()}" : null);
        }
        catch (Exception ex)
        {
            // Keep the previous overlay and show what went wrong, so a typo never kills the overlay.
            ShowStatus($"Fel i {Path.GetFileName(_overlayFile)}:\n{ex.Message}", isError: true);
        }
    }

    private static string ReadShared(string path)
    {
        // The editor may still hold the file open; retry briefly.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(50);
            }
        }
    }

    private void ShowStatus(string? text, bool isError = false)
    {
        _status.Text = text;
        _status.IsVisible = text is not null;
        _status.Background = new SolidColorBrush(isError ? Color.FromArgb(220, 140, 0, 0) : Color.FromArgb(200, 0, 0, 0));
    }
}
