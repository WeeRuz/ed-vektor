using System.Reflection;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using EdVektor.App.Services;

namespace EdVektor.App.Overlays;

/// <summary>
/// The look of one overlay: an .axaml file read while the app runs, so it can be changed without building the app.
/// The built-in layout ships inside the app; "Edit layout" copies it to the app's data folder (overlays\) and from then
/// on that copy is used, reloaded the moment it is saved. A broken file never breaks the overlay: the last layout that
/// worked stays and <see cref="Error"/> says what is wrong. While developing, the built-in file is read (and watched)
/// in the source tree, so a change to it shows at once too.
/// The built-in layouts are also compiled into the app: as long as the one in use is exactly the built-in text, overlays
/// are built from the compiled copy (fast). Compiling XAML while the app runs is slow (a second or more for the first
/// one), so the runtime loader is used only for your own copy or a built-in file changed since the build.
/// </summary>
public sealed class OverlayLayout : IDisposable
{
    private readonly DispatcherTimer _reload;
    private readonly List<FileSystemWatcher> _watchers = [];
    private string? _good;
    private bool _compiled;
    private Control? _spare;

    public OverlayLayout(string fileName)
    {
        FileName = fileName;
        _reload = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _reload.Tick += (_, _) => { _reload.Stop(); Reload(); };
    }

    /// <summary>The layouts you changed yourself: %APPDATA%\EDVektor\overlays.</summary>
    public static string UserFolder { get; set; } = Path.Combine(SavedState.Folder, "overlays");

    /// <summary>The built-in layouts in the source tree, when running from a build of it; null in a release.</summary>
    public static string? SourceFolder { get; } = typeof(OverlayLayout).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "OverlayLayoutSourceDir")?.Value is { Length: > 0 } dir && Directory.Exists(dir) ? dir : null;

    public string FileName { get; }

    /// <summary>Where your own copy of the layout is (whether or not it exists yet).</summary>
    public string UserFile => Path.Combine(UserFolder, FileName);

    /// <summary>Your own copy is in use.</summary>
    public bool IsCustom { get; private set; }

    /// <summary>What is wrong with the layout file, or null when it loaded.</summary>
    public string? Error { get; private set; }

    /// <summary>When the layout in use was last read.</summary>
    public DateTime? LoadedAt { get; private set; }

    /// <summary>The layout was read again (or failed to): overlays build themselves anew. On the UI thread.</summary>
    public event Action? Changed;

    /// <summary>Reads the layout and starts watching for changes. On the UI thread.</summary>
    public void Start()
    {
        Reload();
        Watch(UserFolder, create: false);
        if (SourceFolder is { } src) Watch(src, create: false);
    }

    /// <summary>A new control from the layout, or null when no layout has ever loaded.</summary>
    public Control? Build()
    {
        if (_good is null) return null;
        try
        {
            if (_compiled) return (Control)AvaloniaXamlLoader.Load(CompiledUri);
            // Your own layout was read (and built) once when it was loaded: the first overlay gets that copy.
            if (_spare is { } spare)
            {
                _spare = null;
                return spare;
            }
            return AvaloniaRuntimeXamlLoader.Parse<Control>(_good, typeof(OverlayLayout).Assembly);
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return null;
        }
    }

    /// <summary>The compiled built-in layout.</summary>
    private Uri CompiledUri => new($"avares://EDVektor/Overlays/Layouts/{FileName}");

    /// <summary>The built-in layout as text.</summary>
    public string BuiltInText()
    {
        if (SourceFolder is { } src && File.Exists(Path.Combine(src, FileName))) return ReadShared(Path.Combine(src, FileName));
        return ShippedText();
    }

    /// <summary>The built-in layout as it was when the app was built (what is compiled in).</summary>
    private string ShippedText()
    {
        using var stream = typeof(OverlayLayout).Assembly.GetManifestResourceStream("OverlayLayout." + FileName)
            ?? throw new FileNotFoundException("Built-in overlay layout missing", FileName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Makes your own copy of the built-in layout (if there is none) and returns its path.</summary>
    public string EnsureUserFile()
    {
        if (!File.Exists(UserFile))
        {
            Directory.CreateDirectory(UserFolder);
            File.WriteAllText(UserFile, WithGuide(BuiltInText()));
            EnsureWatched();
            Reload();
        }
        return UserFile;
    }

    /// <summary>
    /// Your copy gets a short guide after the layout's own notes (what it can bind to): how to change colours, sizes,
    /// fonts and what is shown, and how to go back. Only in your copy; the built-in layouts stay as they are.
    /// </summary>
    internal static string WithGuide(string layout)
    {
        var end = layout.IndexOf("-->", StringComparison.Ordinal);
        var at = end >= 0 && layout.TrimStart().StartsWith("<!--", StringComparison.Ordinal) ? end + 3 : 0;
        return layout[..at] + Guide + layout[at..];
    }

    private const string Guide = """

<!--
  ======================================================================================================================
  YOUR OWN COPY OF THIS OVERLAY
  ======================================================================================================================
  Change anything below and save: the overlay and its preview on Systems > HUD overlays change at once, no restart.
  "Back to built-in" on that page goes back to the app's layout (this file is kept beside it as .bak).

  COLOURS
    {DynamicResource AccentBrush} and the other ...Brush names are the colours of the theme in use, so the overlay
    follows when you change theme. The ones you have:
      TextBrush, DimBrush, FaintBrush        text: main, secondary, quietest
      AccentBrush, AccentSoftBrush           the theme's colour: headings, what matters
      GoodBrush, WarnBrush, BadBrush         ok / careful / wrong (scoopable, missing data, danger)
      GoldBrush, InfoBrush, EliteOrangeBrush valuable, neutral information, other commanders
      OverlayPanelBrush, OverlayEdgeBrush    the dark glass behind the overlay and its thin frame
    Or write a colour of your own: #RRGGBB, or #AARRGGBB with opacity first (00 = invisible, 80 = half, FF = solid),
    e.g. Foreground="#FF7A00". A colour of your own stays the same in every theme.
    The overlay's Opacity setting fades only the panel's Background (the outermost Border), never the text.

  SIZES (all in pixels)
    FontSize="12"          text size
    Width="330"            how wide the overlay is (on the outermost Border); the height follows the content
    Padding="12,9,12,11"   space inside an edge: left, top, right, bottom (one number = all four)
    Margin="0,4,0,0"       space outside an element, the same order
    Spacing="4"            the gap between the things in a StackPanel

  FONTS
    {DynamicResource UiFont}, MonoFont (numbers line up), DisplayFont (headings), LabelFont. A font installed on your
    PC works too: FontFamily="Segoe UI". FontWeight="SemiBold" or "Bold" for heavier text.

  SHOW LESS OR MORE
    IsVisible="False" hides an element and everything in it. Delete it instead if you never want it.
    To show something new, add a TextBlock with Text="{Binding Name}" using a name from the list at the top.

  A MISTAKE?
    The overlay keeps the last layout that worked, and Systems > HUD overlays shows the error with its line number.
  ======================================================================================================================
-->
""";

    /// <summary>Goes back to the built-in layout. Your copy is kept beside it as .bak, in case.</summary>
    public void UseBuiltIn()
    {
        if (!File.Exists(UserFile)) return;
        try
        {
            File.Move(UserFile, UserFile + ".bak", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = "Could not move your layout aside: " + ex.Message;
        }
        Reload();
    }

    public void Reload()
    {
        string text;
        bool custom;
        try
        {
            custom = File.Exists(UserFile);
            text = custom ? ReadShared(UserFile) : BuiltInText();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"Could not read {FileName}: {ex.Message}";
            Changed?.Invoke();
            return;
        }
        // The built-in layout unchanged since the build: use the compiled copy, nothing to check.
        if (!custom && SameText(text, ShippedText()))
        {
            _spare = null;
            _good = text;
            _compiled = true;
            IsCustom = false;
            Error = null;
            LoadedAt = DateTime.Now;
            Changed?.Invoke();
            return;
        }
        try
        {
            // Parse once to check it; each overlay window and preview then builds its own copy.
            using (Perf.Activity($"Overlay layout {FileName}: compiled while running ({(custom ? "your own copy" : "changed since the build")})"))
                _spare = AvaloniaRuntimeXamlLoader.Parse<Control>(text, typeof(OverlayLayout).Assembly);
            _good = text;
            _compiled = false;
            IsCustom = custom;
            Error = null;
            LoadedAt = DateTime.Now;
        }
        catch (Exception ex)
        {
            // Keep what worked.
            Error = ex.Message;
            if (_good is null && custom)
            {
                // Your copy has never worked: show the built-in one meanwhile.
                try { _good = ShippedText(); _compiled = true; _spare = null; } catch (Exception e) when (e is IOException or FileNotFoundException) { }
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Same layout text, whatever the line endings (git may check files out with either).</summary>
    private static bool SameText(string a, string b) =>
        string.Equals(a.Replace("\r\n", "\n").Trim(), b.Replace("\r\n", "\n").Trim(), StringComparison.Ordinal);

    private bool _userWatched;

    private void EnsureWatched()
    {
        if (!_userWatched) Watch(UserFolder, create: false);
    }

    private void Watch(string dir, bool create)
    {
        if (create) Directory.CreateDirectory(dir);
        if (!Directory.Exists(dir)) return;
        if (dir == UserFolder) _userWatched = true;
        try
        {
            var watcher = new FileSystemWatcher(dir)
            {
                Filter = FileName,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            // Editors write a file several times per save: wait for it to settle.
            FileSystemEventHandler soon = (_, _) => Dispatcher.UIThread.Post(() => { _reload.Stop(); _reload.Start(); });
            watcher.Changed += soon;
            watcher.Created += soon;
            watcher.Deleted += soon;
            watcher.Renamed += (s, e) => soon(s, e);
            _watchers.Add(watcher);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Cannot watch {dir} for overlay changes: {ex.Message}");
        }
    }

    private static string ReadShared(string path)
    {
        // The editor may still hold the file open: try again for a moment.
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

    public void Dispose()
    {
        _reload.Stop();
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
    }
}
