using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Services.Ui;

namespace EdVektor.App.Overlays;

/// <summary>One kind of overlay the app has.</summary>
/// <param name="Key">Stable id, also the key of its settings.</param>
/// <param name="Title">Name shown on System › HUD overlays.</param>
/// <param name="Description">One line on what it shows.</param>
/// <param name="LayoutFile">Its layout (Overlays/Layouts in the source, overlays\ in the data folder once edited).</param>
/// <param name="DefaultPlace">Where it first opens, as a fraction of the main screen's working area (top-left corner).</param>
/// <param name="EnabledByDefault">Switched on until you switch it off.</param>
/// <param name="SnapToEdge">
/// It sits against an edge of the screen (the toast strip, so toasts slide in from outside the screen): it first
/// opens against the right edge (<paramref name="DefaultPlace"/>.Y down from the top), and wherever it is dropped it
/// goes flush against the nearest edge (<see cref="OverlayEntry.Edge"/>).
/// </param>
/// <param name="IconKey">Its icon on System › HUD overlays (a key in Assets/Icons.axaml).</param>
public sealed record OverlayDefinition(string Key, string Title, string Description, string LayoutFile, Point DefaultPlace,
    bool EnabledByDefault = true, bool SnapToEdge = false, string IconKey = "Icon.Overlays");

/// <summary>One overlay: what it is, its layout, its settings, its data and (while it is on) its window.</summary>
public sealed class OverlayEntry
{
    private readonly OverlayManager _manager;

    internal OverlayEntry(OverlayManager manager, OverlayDefinition definition, OverlayItemSettings settings, object data)
    {
        _manager = manager;
        Definition = definition;
        Settings = settings;
        Data = data;
        Layout = new OverlayLayout(definition.LayoutFile);
    }

    public OverlayDefinition Definition { get; }
    public OverlayItemSettings Settings { get; }
    public OverlayLayout Layout { get; }

    /// <summary>What the layout binds to.</summary>
    public object Data { get; }

    public OverlayWindow? Window { get; internal set; }

    /// <summary>Shows even while the game is not in front, whatever the overlays' rule says (the toasts' own setting).</summary>
    public Func<bool>? ShowAlways { get; set; }

    /// <summary>Shown whatever the rules say until then (a test toast while you are on the app's page).</summary>
    internal DateTime ForcedUntil { get; private set; }

    /// <summary>Shows the overlay for a while even if the game is not in front (trying it from the app).</summary>
    public void ForceShow(TimeSpan time)
    {
        var until = DateTime.UtcNow + time;
        if (until > ForcedUntil) ForcedUntil = until;
        _manager.Update();
        Avalonia.Threading.DispatcherTimer.RunOnce(_manager.Update, time + TimeSpan.FromMilliseconds(100));
    }

    internal bool ShownAnyway => ShowAlways?.Invoke() == true || ForcedUntil > DateTime.UtcNow;

    /// <summary>The edge it sits against (overlays that <see cref="OverlayDefinition.SnapToEdge"/>).</summary>
    public ScreenEdge Edge { get; private set; } = ScreenEdge.Right;

    /// <summary>It was put against another edge (or first placed). On the UI thread.</summary>
    public event Action<ScreenEdge>? EdgeChanged;

    /// <summary>The window opened, was dropped or changed size: put it flush against the nearest edge.</summary>
    internal void Snap()
    {
        if (!Definition.SnapToEdge || Window is not { } w) return;
        if (Settings.X is null) w.Position = _manager.DefaultPosition(this);
        if (_manager.SnapPlace(w) is not { } snap) return;
        if (w.Position != snap.Position) w.Position = snap.Position;
        if (Settings.X != snap.Position.X || Settings.Y != snap.Position.Y)
        {
            Settings.X = snap.Position.X;
            Settings.Y = snap.Position.Y;
            _manager.SaveSoon();
        }
        if (snap.Edge != Edge || !_edgeTold)
        {
            _edgeTold = true;
            Edge = snap.Edge;
            EdgeChanged?.Invoke(snap.Edge);
        }
    }

    private bool _edgeTold;

    /// <summary>Where the window would go against its nearest edge (while it is dragged by hand).</summary>
    internal PixelPoint? SnapPlace(OverlayWindow w) => _manager.SnapPlace(w)?.Position;

    /// <summary>Size or opacity changed (the wheel in edit mode, or the page).</summary>
    public event Action? LookChanged;

    internal void Moved(PixelPoint position)
    {
        Settings.X = position.X;
        Settings.Y = position.Y;
        _manager.SaveSoon();
    }

    public void SetScale(double scale)
    {
        scale = Math.Round(Math.Clamp(scale, OverlayItemSettings.MinScale, OverlayItemSettings.MaxScale), 2);
        if (scale == Settings.Scale) return;
        Settings.Scale = scale;
        Window?.ApplyLook();
        _manager.SaveSoon();
        LookChanged?.Invoke();
    }

    public void SetOpacity(double opacity)
    {
        opacity = Math.Round(Math.Clamp(opacity, OverlayItemSettings.MinOpacity, 1.0), 2);
        if (opacity == Settings.Opacity) return;
        Settings.Opacity = opacity;
        Window?.ApplyLook();
        _manager.SaveSoon();
        LookChanged?.Invoke();
    }

    /// <summary>Back to where it first opened.</summary>
    public void ResetPlace()
    {
        Settings.X = Settings.Y = null;
        if (Window is { } w) w.Position = _manager.DefaultPosition(this);
        Snap();
        _manager.SaveSoon();
    }
}

/// <summary>
/// All in-game overlays. Opens a window for each overlay that is on, keeps it over the game, hides them while the game
/// is not the window in front (if asked to), and lets them be moved: Ctrl+Alt+O (from inside the game too) or
/// "Move overlays" on System › HUD overlays. Ctrl+Alt+H switches all overlays off and on. Every change is saved.
/// </summary>
public sealed class OverlayManager : ObservableObject, IDisposable
{
    private const int HotkeyEdit = 0x4F01, HotkeyHide = 0x4F02;
    private static readonly string[] GameProcesses = ["EliteDangerous64", "EliteDangerous32", "EliteDangerous"];

    private readonly SettingsStore _store;
    private readonly DispatcherTimer _save;
    private readonly DispatcherTimer _watchGame;
    private readonly Dictionary<uint, bool> _gamePids = [];
    private Window? _main;
    private IntPtr _mainHwnd;
    private bool _started;
    private bool _editing;
    private bool? _gameInFront;

    public OverlayManager(SettingsStore store, IEnumerable<(OverlayDefinition Definition, object Data)> overlays)
    {
        _store = store;
        Settings = store.Current.Overlays;
        Entries = overlays.Select(o =>
        {
            var fresh = !Settings.Items.ContainsKey(o.Definition.Key);
            var item = Settings.Item(o.Definition.Key);
            if (fresh) item.Enabled = o.Definition.EnabledByDefault;
            return new OverlayEntry(this, o.Definition, item, o.Data);
        }).ToList();
        _save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _save.Tick += (_, _) => { _save.Stop(); _store.Save(); };
        _watchGame = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
        _watchGame.Tick += (_, _) => CheckGame();
    }

    public OverlaySettings Settings { get; }
    public IReadOnlyList<OverlayEntry> Entries { get; }

    /// <summary>Overlays can be dragged and resized; they show whether or not the game is in front.</summary>
    public bool IsEditing
    {
        get => _editing;
        set
        {
            if (!value) EditingOnly = null;
            if (!Set(ref _editing, value)) return;
            foreach (var e in Entries) e.Window?.SetEditing(IsBeingMoved(e));
            if (!value) foreach (var e in Entries) e.Snap();
            Update();
        }
    }

    /// <summary>Only this overlay is being moved (its own Move button); null when all are (or none).</summary>
    public string? EditingOnly { get; private set; }

    /// <summary>Moves only the overlay with <paramref name="key"/> (or stops moving).</summary>
    public void ToggleEditing(string key)
    {
        if (IsEditing)
        {
            IsEditing = false;
            return;
        }
        if (!Enabled) Enabled = true;
        EditingOnly = key;
        IsEditing = true;
    }

    /// <summary>The overlay has its frame and can be dragged now.</summary>
    public bool IsBeingMoved(OverlayEntry e) => IsEditing && (EditingOnly is null || EditingOnly == e.Definition.Key);

    public bool Enabled
    {
        get => Settings.Enabled;
        set
        {
            if (Settings.Enabled == value) return;
            Settings.Enabled = value;
            if (!value) IsEditing = false;
            OnPropertyChanged();
            SaveSoon();
            Update();
        }
    }

    public bool OnlyWithGame
    {
        get => Settings.OnlyWithGame;
        set
        {
            if (Settings.OnlyWithGame == value) return;
            Settings.OnlyWithGame = value;
            OnPropertyChanged();
            SaveSoon();
            Update();
        }
    }

    /// <summary>Elite Dangerous is the window in front; null where that cannot be told (not Windows).</summary>
    public bool? GameInFront
    {
        get => _gameInFront;
        private set { if (Set(ref _gameInFront, value)) Update(); }
    }

    /// <summary>Whether the hotkeys could be registered (another program may own them); null before start.</summary>
    public bool? HotkeysOk { get; private set; }

    /// <summary>Starts the overlays once the main window is up. Layouts are read here, on the UI thread.</summary>
    public void Start(Window main)
    {
        if (_started) return;
        _started = true;
        _main = main;
        foreach (var e in Entries)
        {
            var entry = e;
            entry.Layout.Changed += () => entry.Window?.Rebuild();
            entry.Layout.Start();
        }
        if (OperatingSystem.IsWindows() && main.TryGetPlatformHandle()?.Handle is { } hwnd)
        {
            _mainHwnd = hwnd;
            Win32Properties.AddWndProcHookCallback(main, WndProc);
            const uint mods = OverlayWin32.MOD_CONTROL | OverlayWin32.MOD_ALT | OverlayWin32.MOD_NOREPEAT;
            var ok = OverlayWin32.RegisterHotKey(hwnd, HotkeyEdit, mods, 'O');
            ok &= OverlayWin32.RegisterHotKey(hwnd, HotkeyHide, mods, 'H');
            HotkeysOk = ok;
            OnPropertyChanged(nameof(HotkeysOk));
            CheckGame();
            _watchGame.Start();
        }
        Update();
    }

    /// <summary>A switch changed: open or close windows, show or hide them.</summary>
    public void Update()
    {
        if (!_started) return;
        var rule = IsEditing || !OnlyWithGame || GameInFront != false;
        foreach (var e in Entries)
        {
            var shown = rule || e.ShownAnyway;
            var wanted = Enabled && e.Settings.Enabled;
            if (wanted && e.Window is null)
            {
                var w = new OverlayWindow(e) { Position = Place(e) };
                e.Window = w;
                w.SetEditing(IsBeingMoved(e));
                w.SetShown(shown); // applied when the window opens: hidden at once if the game is not in front
                w.Show();
            }
            else if (!wanted && e.Window is { } open)
            {
                e.Window = null;
                open.Close();
            }
            else e.Window?.SetShown(shown);
        }
        OnPropertyChanged(nameof(StatusText));
    }

    /// <summary>What the overlays are doing, for the page.</summary>
    public string StatusText =>
        !Enabled ? "Overlays are off. Ctrl+Alt+H switches them on from the game."
        : IsEditing ? "Moving overlays: drag them, scroll to resize. Ctrl+Alt+O or Done when finished."
        : !OnlyWithGame ? "Overlays are always on top, game or not."
        : GameInFront switch
        {
            true => "Elite Dangerous is in front: overlays are showing.",
            false => "Overlays show when Elite Dangerous is the window in front.",
            null => "Overlays are showing (which window is in front can only be told on Windows).",
        };

    internal PixelPoint Place(OverlayEntry e)
    {
        if (e.Settings is { X: { } x, Y: { } y } && _main is not null)
        {
            var areas = _main.Screens.All.Select(s => new ScreenRect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)).ToList();
            // Only the corner has to be on a screen that is still there (a monitor may have been unplugged).
            if (WindowPlacementFit.Fit(new ScreenRect(x, y, 160, 40), areas) is { } fit) return new PixelPoint(fit.X, fit.Y);
        }
        return DefaultPosition(e);
    }

    internal PixelPoint DefaultPosition(OverlayEntry e)
    {
        var screen = _main?.Screens.Primary ?? _main?.Screens.All.FirstOrDefault();
        if (screen is null) return new PixelPoint(60, 200);
        var a = screen.WorkingArea;
        if (e.Definition.SnapToEdge)
        {
            var w = e.Window is { } win ? (int)Math.Ceiling(win.Bounds.Width * win.RenderScaling) : 0;
            var b = screen.Bounds;
            return new PixelPoint(b.Right - w, a.Y + (int)(a.Height * e.Definition.DefaultPlace.Y));
        }
        return new PixelPoint(a.X + (int)(a.Width * e.Definition.DefaultPlace.X), a.Y + (int)(a.Height * e.Definition.DefaultPlace.Y));
    }

    /// <summary>
    /// Where a window goes flush against the nearest edge of the screen it is mostly on (the whole screen, not the
    /// working area: the game covers the taskbar), kept inside that screen along the edge.
    /// </summary>
    internal (PixelPoint Position, ScreenEdge Edge)? SnapPlace(Window w)
    {
        if (_main is null) return null;
        var width = (int)Math.Ceiling(w.Bounds.Width * w.RenderScaling);
        var height = (int)Math.Ceiling(w.Bounds.Height * w.RenderScaling);
        if (width <= 0 || height <= 0) return null;
        var p = w.Position;
        var centre = new PixelPoint(p.X + width / 2, p.Y + height / 2);
        var screen = _main.Screens.ScreenFromPoint(centre) ?? _main.Screens.Primary ?? _main.Screens.All.FirstOrDefault();
        if (screen is null) return null;
        var place = EdgeSnap.Place(new ScreenRect(p.X, p.Y, width, height),
            new ScreenRect(screen.Bounds.X, screen.Bounds.Y, screen.Bounds.Width, screen.Bounds.Height));
        return (new PixelPoint(place.X, place.Y), place.Edge);
    }

    internal void SaveSoon()
    {
        _save.Stop();
        _save.Start();
    }

    private void CheckGame()
    {
        var hwnd = OverlayWin32.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return;
        OverlayWin32.GetWindowThreadProcessId(hwnd, out var pid);
        // ED Vektor's own window counts as "not the game" (overlays being moved show anyway).
        if (pid == Environment.ProcessId) { GameInFront = false; return; }
        if (!_gamePids.TryGetValue(pid, out var isGame))
        {
            try
            {
                using var p = Process.GetProcessById((int)pid);
                isGame = GameProcesses.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                isGame = false;
            }
            if (_gamePids.Count > 200) _gamePids.Clear();
            _gamePids[pid] = isGame;
        }
        GameInFront = isGame;
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != OverlayWin32.WM_HOTKEY) return IntPtr.Zero;
        switch ((int)wParam)
        {
            case HotkeyEdit:
                handled = true;
                if (!Enabled) Enabled = true;
                EditingOnly = null;
                IsEditing = !IsEditing;
                break;
            case HotkeyHide:
                handled = true;
                Enabled = !Enabled;
                break;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _save.Stop();
        _watchGame.Stop();
        if (_mainHwnd != IntPtr.Zero)
        {
            OverlayWin32.UnregisterHotKey(_mainHwnd, HotkeyEdit);
            OverlayWin32.UnregisterHotKey(_mainHwnd, HotkeyHide);
        }
        foreach (var e in Entries)
        {
            e.Window?.Close();
            e.Window = null;
            e.Layout.Dispose();
        }
        _store.Save();
    }
}
