# Overlay prototype (Avalonia)

A small prototype built to show that Avalonia handles overlays without fuss. It was made to be tested and thrown
away, not built on; the real overlays live in `src/EdVektor.App/Overlays/`.

It verifies:
- A **transparent, borderless** window without the Windows title bar and frame.
- **Always on top** of Elite Dangerous (with the game in *Borderless* mode).
- **Click-through**: mouse clicks go straight through to the game, and the overlay never takes focus.
- **Live design**: the overlay's look is in [`Overlays/overlay.axaml`](Overlays/overlay.axaml). Save the file while
  the app runs and the overlay updates at once.

## Run

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (Windows x64).
2. In a terminal:
   ```
   cd prototypes\OverlayPrototype
   dotnet run
   ```
3. The overlay appears in the top left corner. Start Elite Dangerous in **Borderless** mode
   (Options → Graphics → Display → Fullscreen: *Borderless*). Exclusive full screen never shows other windows on top.

The prototype has no release of its own; releases build the app (see the README in the repository root).

## Hotkeys (work while the game has focus)

| Key | Does |
|---|---|
| `Ctrl+Alt+O` | Toggle between **locked** (click-through) and **edit** (orange frame, drag the overlay with the mouse) |
| `Ctrl+Alt+R` | Reload the overlay file by hand |
| `Ctrl+Alt+Q` | Quit |

With `dotnet run`, `Ctrl+C` in the terminal also closes the app (in Git Bash too: when `dotnet run` ends, the overlay
goes with it), and the terminal shows whether the hotkeys could be registered (they fail if another program already
uses the same combination). Emergency exit: `taskkill /IM OverlayPrototype.exe /F`.

Edit mode also shows a line with the window's Win32 style and transparency level. If something does not work, that
line is useful to include in a report.

## What to test

1. **Transparency:** can you see the game around and through the semi-transparent panel? The ring in the bottom right
   has a fully transparent fill.
2. **Click-through:** click the panel in locked mode. The click should land in the game, and the game should keep focus.
3. **On top:** does the overlay stay on top when you click in the game, change ships, open the galaxy map and so on?
4. **Live design:** open `Overlays/overlay.axaml` in any editor, change a colour or a text, and save. The overlay
   should update within a second. Save something broken: the old version should stay and the error is shown in red.

The overlay file is read from the source folder (not `bin/`), so changes show without rebuilding.

## How it works

- `OverlayWindow.cs`: the window. Avalonia handles transparency (`TransparencyLevelHint = Transparent`), the missing
  frame (`WindowDecorations = None`) and `Topmost`.
- Click-through uses the Win32 styles `WS_EX_LAYERED | WS_EX_TRANSPARENT` (plus `WS_EX_NOACTIVATE` and
  `WS_EX_TOOLWINDOW`, so the window never takes focus and does not show in Alt+Tab). All the Win32 code is in
  `Win32.cs`, about 50 lines.
- The hotkeys are global (`RegisterHotKey`), since a click-through window never gets keyboard focus.
- Every 2 seconds the window is put on top again, in case the game has pushed it back.
- The overlay is parsed at run time with `AvaloniaRuntimeXamlLoader`, and a `FileSystemWatcher` reloads it when the
  file is saved.

## Status

Built with .NET 10 and Avalonia 12.1.6. Verified on 2026-11-20 on Windows on top of the game: transparency,
click-through, always on top, global hotkeys and live reload (including the error display) all worked. Compiling,
loading XAML at run time and live reload were also tried on Linux.
