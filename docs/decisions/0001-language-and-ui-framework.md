# 0001 – Language and UI framework

**Decision:** C# / .NET with Avalonia.
**Date:** 2026-11-19
**Status:** Decided

## Requirements
- Overlays: transparent, borderless windows that always stay on top and can let clicks through, without lots of
  debugging (this was a major problem with Rust/egui in the earlier app, Elite Nexus).
- The look must be fully customisable, including removing the Windows title bar and buttons.
- Overlays must be redesignable while the app is running.
- Good-looking graphics, e.g. bodies drawn as lit spheres with atmospheres and rings.
- Sound and generated voice messages (TTS).
- Reading and writing JSON and XML.
- A native app, not web-based.

## Why Avalonia
- Borderless, transparent and always-on-top windows are built-in window properties. Click-through needs one small
  Win32 call (`WS_EX_TRANSPARENT`).
- Draws with Skia on the GPU. Custom drawing and shaders (SkSL) are enough for the body graphics.
- XAML and styles can be loaded while the app runs, so overlays can be files that are edited and update at once. The
  styles use CSS-like selectors.
- JSON (`System.Text.Json`) and XML (`System.Xml.Linq`) are built in.
- Sound through e.g. NAudio; TTS through Windows voices, possibly a neural voice later.
- Runs on Windows, Linux and macOS.

## Alternatives that were ruled out
- **Tauri / Electron:** web-based UI; a native app was preferred.
- **Qt/QML:** powerful, but C++ is heavier to develop in, and Python too slow for large journal histories.
- **WPF:** proven transparency, but Windows only.
- **Rust + Slint / egui:** immature support for overlay windows; risk of the same problems as in Elite Nexus.

## To verify early
- A prototype of an overlay window on top of the game (borderless): transparency, click-through and staying on top.

**Verified 2026-11-20:** the overlay prototype (`prototypes/OverlayPrototype/`) was run on Windows on top of the
game. Transparency, click-through, always on top, global hotkeys and live design all worked without problems.

## Later notes
- The voice ended up as Windows voices (SAPI) plus KittenTTS through sherpa-onnx (`src/EdVektor.Voice`).
