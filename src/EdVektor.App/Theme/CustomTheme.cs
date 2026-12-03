using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EdVektor.App.Services;

namespace EdVektor.App.Themes;

/// <summary>
/// "My theme": a theme of your own in themes\my-theme.axaml next to settings.json, like a layout of your own for an
/// overlay. Settings › Themes writes it as a copy of the theme in use, with notes on what every colour paints; you
/// change it in any text editor and restart. Under it lies Vektor, so a key it leaves out (or one added in a later
/// version) still has a colour.
/// </summary>
public static partial class CustomTheme
{
    public const string Key = "Custom";
    private const string FileName = "my-theme.axaml";

    public static string Folder { get; set; } = Path.Combine(SavedState.Folder, "themes");
    public static string FilePath => Path.Combine(Folder, FileName);
    public static bool Exists => File.Exists(FilePath);

    /// <summary>Why my theme could not be used at this start (the app fell back to Vektor), or null.</summary>
    public static string? StartError { get; set; }

    /// <summary>The theme card for my theme, from what the file says now; null when there is no file.</summary>
    public static AppTheme? Theme()
    {
        if (!Exists) return null;
        string text;
        DateTime stamp;
        try
        {
            text = File.ReadAllText(FilePath);
            stamp = File.GetLastWriteTimeUtc(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        string Colour(string key, string fallback) =>
            Regex.Match(text, $"x:Key=\"{key}Color\">\\s*(#[0-9A-Fa-f]{{6,8}})") is { Success: true } m ? m.Groups[1].Value : fallback;
        var v = AppThemes.Vektor;
        return new AppTheme(Key, "My theme", "Your own colours, from " + FileName + " in the themes folder. Edit it, then restart.", "",
            Colour("Window", v.Window), Colour("Card", v.Card), Colour("Text", v.Text), Colour("Dim", v.Dim), Colour("Accent", v.Accent), Colour("Info", v.Info))
        {
            Light = IsLightText(text),
            Stamp = stamp.Ticks,
        };
    }

    private static bool IsLightText(string text) => LightKey().Match(text) is { Success: true } m && m.Groups[1].Value.Equals("True", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("x:Key=\"ThemeIsLight\">\\s*(True|False)", RegexOptions.IgnoreCase)]
    private static partial Regex LightKey();

    /// <summary>Reads and checks the file: the colours, or why they can't be used.</summary>
    public static (ResourceDictionary? Colours, string? Error) Load()
    {
        try
        {
            var text = File.ReadAllText(FilePath);
            var dictionary = AvaloniaRuntimeXamlLoader.Parse<ResourceDictionary>(text, typeof(CustomTheme).Assembly);
            return (dictionary, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A broken file (a typo in a colour, a missing quote) must never stop the app from starting.
            return (null, ex.Message.Split('\n')[0].Trim());
        }
    }

    /// <summary>Writes my-theme.axaml as a copy of <paramref name="from"/>, with notes. Returns the path.</summary>
    public static string Create(AppTheme from)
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
        text.Append(Guide(from, light));
        text.Append(body[head..].TrimEnd());
        text.Append("\n\n</ResourceDictionary>\n");
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, text.ToString());
        return FilePath;
    }

    private static string BuiltInText(AppTheme theme)
    {
        var name = string.IsNullOrEmpty(theme.File) ? AppThemes.Vektor.File : theme.File;
        if (theme.Key == Key && Exists) return File.ReadAllText(FilePath);
        using var stream = typeof(CustomTheme).Assembly.GetManifestResourceStream("Theme." + name)
                           ?? throw new IOException($"The built-in theme {name} is missing from the app.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string Guide(AppTheme from, string light) => $$"""

  <!--
    ====================================================================================================================
    MY THEME  (made from "{{from.Name}}")
    ====================================================================================================================
    This file is your own theme for ED Vektor. Change any colour below, save, then restart ED Vektor
    (Settings > Themes > Restart now). Choose "My theme" there first if it isn't chosen.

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
        Delete this file to start over: "Make my own theme" writes a fresh copy of the theme in use.
    ====================================================================================================================
  -->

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
