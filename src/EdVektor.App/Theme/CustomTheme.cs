using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EdVektor.App.Services;

namespace EdVektor.App.Themes;

/// <summary>
/// Themes of your own: every .axaml file in the themes folder next to settings.json is one, like a layout of your own
/// for an overlay. Settings › Themes writes a new one as a copy of the theme in use, with notes on what every colour
/// paints; you change it in any text editor and restart. Under it lies Vektor, so a key it leaves out (or one added in
/// a later version) still has a colour.
/// </summary>
public static partial class CustomTheme
{
    /// <summary>A theme of your own is saved as this followed by its file name, e.g. "Custom:my-theme.axaml".</summary>
    public const string Prefix = "Custom:";

    public static string Folder { get; set; } = Path.Combine(SavedState.Folder, "themes");

    public static bool IsCustom(string? key) => key is not null && (key == "Custom" || key.StartsWith(Prefix, StringComparison.Ordinal));

    /// <summary>The file a theme of your own is in. "Custom" alone (the first version) is my-theme.axaml.</summary>
    public static string PathOf(string key) =>
        Path.Combine(Folder, Path.GetFileName(key.StartsWith(Prefix, StringComparison.Ordinal) ? key[Prefix.Length..] : "my-theme.axaml"));

    /// <summary>Every theme of your own, from what its file says now, by name.</summary>
    public static IReadOnlyList<AppTheme> All()
    {
        try
        {
            if (!Directory.Exists(Folder)) return [];
            return Directory.GetFiles(Folder, "*.axaml")
                .Select(f => Theme(Prefix + Path.GetFileName(f)))
                .OfType<AppTheme>()
                .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The theme card for a theme of your own, from what its file says now; null when there is no file.</summary>
    public static AppTheme? Theme(string key)
    {
        var path = PathOf(key);
        string text;
        DateTime stamp;
        try
        {
            if (!File.Exists(path)) return null;
            text = File.ReadAllText(path);
            stamp = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        string Colour(string name, string fallback) =>
            Regex.Match(text, $"x:Key=\"{name}Color\">\\s*(#[0-9A-Fa-f]{{6,8}})") is { Success: true } m ? m.Groups[1].Value : fallback;
        var file = Path.GetFileName(path);
        var name = NameKey().Match(text) is { Success: true } n && n.Groups[1].Value.Trim() is { Length: > 0 } given ? given : Path.GetFileNameWithoutExtension(file);
        var v = AppThemes.Vektor;
        return new AppTheme(Prefix + file, name, $"Your own theme, in {file} in the themes folder.", "",
            Colour("Window", v.Window), Colour("Card", v.Card), Colour("Text", v.Text), Colour("Dim", v.Dim), Colour("Accent", v.Accent), Colour("Info", v.Info))
        {
            Light = LightKey().Match(text) is { Success: true } m && m.Groups[1].Value.Equals("True", StringComparison.OrdinalIgnoreCase),
            Stamp = stamp.Ticks,
        };
    }

    [GeneratedRegex("x:Key=\"ThemeIsLight\">\\s*(True|False)", RegexOptions.IgnoreCase)]
    private static partial Regex LightKey();

    [GeneratedRegex("x:Key=\"ThemeName\">([^<]*)<")]
    private static partial Regex NameKey();

    /// <summary>Reads and checks a theme's file: the colours, or why they can't be used.</summary>
    public static (ResourceDictionary? Colours, string? Error) Load(string key)
    {
        try
        {
            var text = File.ReadAllText(PathOf(key));
            var dictionary = AvaloniaRuntimeXamlLoader.Parse<ResourceDictionary>(text, typeof(CustomTheme).Assembly);
            return (dictionary, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A broken file (a typo in a colour, a missing quote) must never stop the app from starting.
            return (null, ex.Message.Split('\n')[0].Trim());
        }
    }

    /// <summary>
    /// Writes a new theme of your own as a copy of <paramref name="from"/> (with notes, unless it is one of your own
    /// already, which has them): my-theme.axaml, then my-theme-2.axaml and so on. Returns its key.
    /// </summary>
    public static string Create(AppTheme from)
    {
        Directory.CreateDirectory(Folder);
        var number = 1;
        string file;
        do file = number == 1 ? "my-theme.axaml" : $"my-theme-{number}.axaml";
        while (File.Exists(Path.Combine(Folder, file)) && ++number < 1000);
        var name = number == 1 ? "My theme" : $"My theme {number}";

        string text;
        if (IsCustom(from.Key) && File.Exists(PathOf(from.Key)))
        {
            text = File.ReadAllText(PathOf(from.Key));
            text = NameKey().Replace(text, $"x:Key=\"ThemeName\">{name}<", 1);
        }
        else text = Annotated(from, name);
        File.WriteAllText(Path.Combine(Folder, file), text);
        return Prefix + file;
    }

    private static string Annotated(AppTheme from, string name)
    {
        var source = BuiltInText(from);
        // The theme's own heading goes; the guide below takes its place.
        source = Regex.Replace(source, @"\A(<ResourceDictionary[^>]*>)\s*<!--.*?-->", "$1", RegexOptions.Singleline);
        foreach (var (key, note) in Notes)
            source = Regex.Replace(source, $"(?m)^([ \\t]*)(<[^>]*x:Key=\"{key}\")", $"$1<!-- {note} -->\n$1$2");
        var light = from.Light ? "True" : "False";
        var body = source.Replace("</ResourceDictionary>", "");
        var text = new StringBuilder();
        var head = body.IndexOf('>') + 1;
        text.Append(body[..head]);
        text.Append(Guide(from, name, light));
        text.Append(body[head..].TrimEnd());
        text.Append("\n\n</ResourceDictionary>\n");
        return text.ToString();
    }

    private static string BuiltInText(AppTheme theme)
    {
        var name = string.IsNullOrEmpty(theme.File) ? AppThemes.Vektor.File : theme.File;
        using var stream = typeof(CustomTheme).Assembly.GetManifestResourceStream("Theme." + name)
                           ?? throw new IOException($"The built-in theme {name} is missing from the app.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string Guide(AppTheme from, string name, string light) => $$"""

  <!--
    ====================================================================================================================
    A THEME OF YOUR OWN  (made from "{{from.Name}}")
    ====================================================================================================================
    This file is your own theme for ED Vektor. Every .axaml file in this folder is a theme: copy this file to make
    another. Change any colour below, save, then restart ED Vektor (Settings > Themes > Restart now). Choose your
    theme there first if it isn't chosen.

    HOW TO WRITE A COLOUR
      #RRGGBB     red, green, blue in hex, e.g. #FF7A00 is the game's orange.
      #AARRGGBB   the same with opacity first: 00 = invisible, 80 = half, FF = solid. #26FF7A00 is a faint orange wash.
      A name also works: White, Black, Transparent, OrangeRed ...
      Any colour picker that shows "hex" gives you the six digits.

    TIPS
      * Start with the four that matter most: WindowColor (the background), CardColor (the panels),
        TextColor (the writing) and AccentColor (buttons, links, what is selected).
      * Keep TextColor far from CardColor (light on dark or dark on light), or text gets hard to read.
      * OnAccentColor is the text ON an accent button: dark on a bright accent, white on a dark one.
      * Good / Warn / Bad mean ok / careful / wrong everywhere in the app. Keep them green / yellow / red-ish.
      * Lines that say {StaticResource SomethingColor} reuse a colour from above: change the colour, they follow.
      * Overlay... colours are the HUD overlays in the game. A layout of your own in the overlays folder keeps
        its own colours.
      * Something wrong in the file? ED Vektor starts with Vektor instead and shows the error in Settings > Themes.
        Delete this file to start over: "New theme" writes a fresh copy of the theme in use.
    ====================================================================================================================
  -->

  <!-- The name on its card in Settings > Themes. -->
  <x:String x:Key="ThemeName">{{name}}</x:String>

  <!-- Light or dark: True if your panels are light and your text dark. Text boxes, menus and scroll bars follow it. -->
  <x:Boolean x:Key="ThemeIsLight">{{light}}</x:Boolean>

""";

    // What each key paints, written above it in the copy. Keys that already carry a note in the theme files are left out.
    private static readonly (string Key, string Note)[] Notes =
    [
        ("WindowColor", "The window's background, behind everything."),
        ("SidebarColor", "The menu and the status bar."),
        ("CardColor", "Panels (cards) on the pages."),
        ("CardHiColor", "A panel or row under the mouse, and raised parts like the selected tab."),
        ("FieldColor", "Text boxes and other fields you type in."),
        ("SeparatorColor", "Thin lines between things, and panel edges."),
        ("TextColor", "Main text."),
        ("DimColor", "Secondary text: descriptions, labels."),
        ("FaintColor", "The quietest text: hints, units, things that are off."),
        ("AccentColor", "THE colour of the theme: buttons, links, selected items, active tabs."),
        ("AccentSoftColor", "A lighter accent for accent-coloured text and small marks."),
        ("AccentBgColor", "A dark accent background, e.g. behind a selected chip."),
        ("OnAccentColor", "Text on top of an accent button."),
        ("GoodColor", "Good news: done, sold, scoopable, biological signals."),
        ("WarnColor", "Careful: warnings, data missing on EDSM or Spansh."),
        ("BadColor", "Bad: errors, danger, not scoopable."),
        ("InfoColor", "Neutral information, your ship in the orrery."),
        ("GoldColor", "Valuable things: first discoveries, high-value bodies."),
        ("WindowBrush", "Brushes: the colours above made usable for the app. Leave these unless you know you want to."),
        ("HoverBrush", "Under the mouse: a faint wash of the accent (keep the opacity low, 10 to 20)."),
        ("ZebraBrush", "Every other row in long lists: barely visible."),
        ("ScrimBrush", "The dark veil behind a dialog."),
        ("PanelRadius", "Shape: corner rounding in pixels. 2 is nearly square, 8 is soft."),
        ("DisplayFont", "Fonts: a font installed on your PC works too, e.g. Segoe UI or Consolas."),
        ("SpaceBrush", "The orrery's background (Transparent = the page). In a light theme make it dark, with light SpaceText/SpaceDim."),
    ];
}
