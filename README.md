# Elite Dangerous Helper App

En ny hjälpapp för Elite Dangerous som följer spelet via dess journal- och statusfiler. Arbetsnamn tills vidare.

Byggs i C# / .NET 10 med Avalonia som GUI-ramverk.

- [Strukturplan](docs/struktur.md) – utgångspunkt, arkitekturprinciper, regler och öppna beslut
- [docs/decisions/](docs/decisions/) – ett dokument per större beslut
- [docs/research/](docs/research/) – anteckningar om spelets dataformat och externa tjänster
- [src/EdHelper.App/](src/EdHelper.App/) – appen
- [prototypes/OverlayPrototype/](prototypes/OverlayPrototype/) – prototyp som verifierar overlay-fönster (transparens, klick-igenom, live-design)

## Köra appen
Kräver [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet run --project src/EdHelper.App
```

Ctrl+C i terminalen stänger appen. Snabbtangenter i huvudfönstret: Ctrl+K snabbsök sektion, Ctrl+Tab nästa sektion, Ctrl+B fäll ihop menyn.

## Release (exe för Windows)
Pusha en versionstagg, med eller utan `v`:

```bash
git tag v0.1.0
git push origin v0.1.0
```

GitHub Actions kör testerna, bygger `EdHelper.exe` (behöver ingen .NET installerad) och lägger upp den som en zip under [Releases](https://github.com/weeruz/elite-dangerous-helper-app/releases). Versionsnumret i appen blir taggens. Taggar med bindestreck (t.ex. `v0.1.0-test`) blir pre-release.

Skapar du releasen på GitHubs Releases-sida i stället läggs zip-filen till i den. En befintlig tagg kan byggas i efterhand under Actions › Release › Run workflow.
