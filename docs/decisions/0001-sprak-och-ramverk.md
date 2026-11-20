# 0001 – Språk och GUI-ramverk

**Beslut:** C# / .NET med Avalonia.
**Datum:** 2026-11-19
**Status:** Beslutat

## Krav
- Overlays: genomskinliga, ramlösa fönster som alltid ligger överst och kan släppa igenom klick, utan mycket felsökning (det var ett stort problem med Rust/egui i Elite Nexus).
- Utseendet ska gå att ändra helt, inklusive att ta bort Windows titelrad och knappar.
- Overlays ska kunna designas om medan appen körs.
- Snygg grafik, t.ex. bodies som upplysta sfärer med atmosfär och ringar.
- Ljud och genererade röstmeddelanden (TTS).
- Läsa och skriva JSON och XML.
- Native app, inte webbaserad.

## Varför Avalonia
- Ramlösa, genomskinliga och alltid-överst-fönster är inbyggda fönsteregenskaper. Klick-igenom kräver ett litet Win32-anrop (`WS_EX_TRANSPARENT`).
- Ritar via Skia med GPU. Egen ritning och shaders (SkSL) räcker för bodies-grafik.
- XAML och stilar kan läsas in medan appen körs, så overlays kan vara filer som redigeras och uppdateras direkt. Stilarna har selektorer som liknar CSS.
- JSON (`System.Text.Json`) och XML (`System.Xml.Linq`) är inbyggt.
- Ljud via t.ex. NAudio; TTS via Windows röster, senare eventuellt Piper för neural röst.
- Fungerar på Windows, Linux och macOS.

## Alternativ som valdes bort
- **Tauri / Electron:** webbaserat UI; WeeRuz föredrar native.
- **Qt/QML:** kraftfullt, men C++ är tyngre att utveckla i och Python för långsamt för stora journalhistoriker.
- **WPF:** beprövad transparens, men bara Windows.
- **Rust + Slint / egui:** omoget stöd för overlay-fönster; risk för samma problem som i Elite Nexus.

## Att verifiera tidigt
- En prototyp av ett overlay-fönster ovanpå spelet (borderless): genomskinlighet, klick-igenom och att det håller sig överst.

**Verifierat 2026-11-20:** overlay-prototypen (`prototypes/OverlayPrototype/`) provkörd av WeeRuz på Windows ovanpå spelet. Genomskinlighet, klick-igenom, alltid överst, globala snabbtangenter och live-design fungerade utan problem.
