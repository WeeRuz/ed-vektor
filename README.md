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
