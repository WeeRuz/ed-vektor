# Overlay-prototyp (Avalonia)

Liten prototyp som ska visa att Avalonia klarar overlays utan krångel. Den är till för att testas och slängas, inte byggas vidare på.

Den ska verifiera:
- **Genomskinligt och ramlöst** fönster utan Windows titelrad och kant.
- **Alltid överst** ovanpå Elite Dangerous (spelet i *Borderless*-läge).
- **Klick-igenom**: musklick går rakt igenom till spelet, och overlayn tar aldrig fokus.
- **Live-design**: overlayns utseende ligger i [`Overlays/overlay.axaml`](Overlays/overlay.axaml). Spara filen medan appen körs så uppdateras overlayn direkt.

## Kör

1. Installera [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (Windows x64).
2. Kör i en terminal:
   ```
   cd prototypes\OverlayPrototype
   dotnet run
   ```
3. Overlayn dyker upp uppe till vänster. Starta Elite Dangerous i **Borderless** (Options → Graphics → Display → Fullscreen: *Borderless*). Exklusiv fullskärm visar aldrig andra fönster ovanpå.

### Eller ladda ner färdig build

Under [Releases](https://github.com/weeruz/elite-dangerous-helper-app/releases) finns en zip med `OverlayPrototype.exe` (behöver ingen .NET installerad). Packa upp och kör exe-filen. Overlay-filen ligger då i `Overlays\overlay.axaml` bredvid exe-filen och kan redigeras live på samma sätt.

En ny release skapas automatiskt när en versionstagg pushas:
```
git tag v0.1.0
git push origin v0.1.0
```
GitHub Actions bygger då Windows-versionen och lägger upp den som en release med zip-filen bifogad. Taggar med bindestreck (t.ex. `v0.1.0-test`) blir pre-release. Workflowen kan också köras manuellt under Actions, då hamnar zip-filen bara som en artifact.

## Snabbtangenter (fungerar medan spelet har fokus)

| Tangent | Gör |
|---|---|
| `Ctrl+Alt+O` | Växla mellan **låst** (klick-igenom) och **edit** (orange ram, dra overlayn med musen) |
| `Ctrl+Alt+R` | Ladda om overlay-filen manuellt |
| `Ctrl+Alt+Q` | Avsluta |

Med `dotnet run` stänger även `Ctrl+C` i terminalen appen (även i Git Bash: avslutas `dotnet run` så följer overlayn med), och terminalen visar om snabbtangenterna gick att registrera (de misslyckas om ett annat program redan använder samma kombination). Nödutgång: `taskkill /IM OverlayPrototype.exe /F`.

I edit-läge visas också en rad med fönstrets Win32-stil och transparensnivå. Om något inte fungerar är den raden bra att skicka med.

## Att testa

1. **Transparens:** syns spelet runt och genom den halvgenomskinliga panelen? Ringen nere till höger har helt genomskinlig fyllning.
2. **Klick-igenom:** klicka på panelen i låst läge. Klicket ska hamna i spelet, och spelet ska behålla fokus.
3. **Överst:** ligger overlayn kvar ovanpå när du klickar i spelet, byter skepp, öppnar galaxkartan osv.?
4. **Live-design:** öppna `Overlays/overlay.axaml` i valfri editor, ändra t.ex. en färg eller text och spara. Overlayn ska uppdateras inom en sekund. Skriv något trasigt och spara: den gamla versionen ska ligga kvar och felet visas i rött.

Overlay-filen läses från källmappen (inte `bin/`), så ändringar syns utan att bygga om.

## Hur det fungerar

- `OverlayWindow.cs`: fönstret. Avalonia sköter genomskinlighet (`TransparencyLevelHint = Transparent`), ramlöshet (`WindowDecorations = None`) och `Topmost`.
- Klick-igenom görs med Win32-stilarna `WS_EX_LAYERED | WS_EX_TRANSPARENT` (plus `WS_EX_NOACTIVATE` och `WS_EX_TOOLWINDOW` så att fönstret aldrig tar fokus och inte syns i Alt+Tab). Allt Win32 finns i `Win32.cs`, ungefär 50 rader.
- Snabbtangenterna är globala (`RegisterHotKey`), eftersom ett klick-igenom-fönster aldrig får tangentbordsfokus.
- Var 2:a sekund läggs fönstret överst igen, ifall spelet har tryckt undan det.
- Overlayn tolkas vid körning med `AvaloniaRuntimeXamlLoader`, och en `FileSystemWatcher` laddar om när filen sparas.

## Status

Byggd med .NET 10 och Avalonia 12.1.6. Kompilering, inläsning av XAML vid körning och live-omladdning (inklusive felvisning) är provkört på Linux. Win32-delarna (klick-igenom, globala tangenter, transparens ovanpå spelet) går bara att prova på Windows och är **inte provkörda än**.
