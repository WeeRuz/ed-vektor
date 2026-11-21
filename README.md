# ED Vektor

En hjälpapp för Elite Dangerous som följer spelet via dess journal- och statusfiler.

Byggs i C# / .NET 10 med Avalonia som GUI-ramverk.

- [Strukturplan](docs/struktur.md) – utgångspunkt, arkitekturprinciper, regler och öppna beslut
- [docs/decisions/](docs/decisions/) – ett dokument per större beslut
- [docs/research/](docs/research/) – anteckningar om spelets dataformat och externa tjänster
- [src/EdVektor.App/](src/EdVektor.App/) – appen
- [prototypes/OverlayPrototype/](prototypes/OverlayPrototype/) – prototyp som verifierar overlay-fönster (transparens, klick-igenom, live-design)

## Köra appen
Kräver [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet run --project src/EdVektor.App
```

Ctrl+C i terminalen stänger appen. Snabbtangenter i huvudfönstret: Ctrl+K snabbsök sektion, Ctrl+Tab nästa sektion, Ctrl+B fäll ihop menyn.

## Release (exe för Windows)
Pusha en versionstagg, med eller utan `v`:

```bash
git tag v0.1.0
git push origin v0.1.0
```

GitHub Actions kör testerna, bygger `EDVektor.exe` (behöver ingen .NET installerad) och lägger upp den som en zip under [Releases](https://github.com/weeruz/elite-dangerous-helper-app/releases). Versionsnumret i appen blir taggens. Taggar med bindestreck (t.ex. `v0.1.0-test`) blir pre-release.

Skapar du releasen på GitHubs Releases-sida i stället läggs zip-filen till i den. En befintlig tagg kan byggas i efterhand under Actions › Release › Run workflow.

## Licenser för tredjepartsdelar
Artprediktionen under Exobiology är en port av [EDEXO](https://bahuckel.com/projects/edexo-compare) (bahuckel), under PolyForm Noncommercial 1.0.0, och dess data är CC BY-NC-SA 3.0. Därför är ED Vektor gratis och icke-kommersiell. Se [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) och mappen `licenses/`; båda följer med i release-zippen.
