# ED Vektor

ED Vektor is a free desktop companion for **Elite Dangerous**. It follows the game while you play by reading the
journal and status files the game writes to your disk, and brings together what you would otherwise need a handful of
tools and websites for: route planning, exploration and exobiology, trading and mining, engineering, missions,
in-game overlays, alerts with a spoken voice, and much more.

Everything that comes from the journal works offline. Online services (EDSM, EDDN, Spansh, EDAstro) are optional,
and nothing is ever uploaded unless you turn it on.

> ED Vektor is free, non-commercial fan software and will stay that way, with no paid versions or features. It is not
> affiliated with or endorsed by Frontier Developments plc.

## Features

The menu is split into groups. Every page keeps its state, so you can close the app and carry on where you left off.

**Cockpit**
- **Bridge**: commander, ship and location at a glance, with your sessions.
- **Route**: the route plotted in the game, jumps left, fuel and scoopable stars, plus Spansh planners
  (galaxy plotter, neutron router, carrier plotter, Road to Riches, colonisation plotter).

**Scanners**
- **Exploration**: the current system as a strip, rows or an orrery, what each body is worth, a to-do list of bodies
  worth mapping, and your exploration history.
- **Boxel**: fly a boxel's systems by number, find its last system, and find boxels near you.
- **Body**: the body you are at or have targeted: atmosphere, gravity, rings, signals and the system around it.
- **Exobiology**: species predicted on nearby bodies, samples taken and payouts, statistics and the codex.
- **Galaxy map**: your path through the galaxy, the current route, named regions, landmarks from EDAstro's
  Galactic Exploration Catalog, and your own pins.

**Economy**
- **Market**: prices at the current station, your cargo and trades, good trades nearby, trade routes and run planning.
- **Mining**: mining sessions and prospector results, ring hotspots, surface mining and where to sell.
- **Colonisation**: construction sites and the commodities they still need.
- **Fleet carrier**: your carrier's location, tritium, finances, orders and jumps.

**Commander**
- **Engineering**: blueprints, materials, engineers, on-foot gear and synthesis, with a shopping list.
- **Hangar**: your ships, where they are stored and how they are fitted.
- **Missions**: where to go, what is left and when missions expire, massacre stacks and mission history.
- **Factions**: the factions where you are, your BGS work, reputation and Powerplay.
- **Discoveries**: unsold data, first discoveries, mappings and footfalls, what you sold and lost, and the codex.

**Records**
- **Logbook**: every event the game has written to its journal, and the companion files (`Status.json`,
  `Market.json`, `Cargo.json` and friends).

**Accolades**
- **Overview** and **Personal Records**: milestones, rare finds and records for bodies, travel, landings and exobiology.
- **App-missions**: made-up daily, weekly, time-limited and contract missions that fit where you are, for points.

**System**
- **HUD overlays**: transparent, click-through overlays on top of the game (next jump, system scan, toasts and more).
- **App Contextuals**: pages the app opens by itself as you move about the game (in the FSS, when docked, on the
  galaxy map and so on).
- **Connections**: EDSM, EDDN, Spansh, Inara and EDAstro settings and live activity.
- **Market data**: the price book behind Market and the EDDN live feed.
- **Alerts**: toasts at the edge of the screen, your own alert rules, and a voice (Windows voices or KittenTTS).
- **Storage**: what ED Vektor keeps on disk and removing what can be fetched again.
- **Settings**: journal folder, menu style, status bar placement and appearance.

A status bar shows credits, an estimate of your unsold cartographic and exobiology data, and a light for each online
service with counts of what was sent and received.

### Online services
- **EDSM**: syncs your journal to your EDSM flight log (with your commander name and API key) and looks up systems.
  Events missed while the app was closed are sent the next time it starts.
- **EDDN**: shares exploration, market, outfitting and shipyard data with the community (and so with Spansh, Inara,
  EDSM and others), and receives the live market feed. Only live events are sent, never old history.
- **Spansh**: route planners and look-ups.
- **EDAstro**: the Galactic Exploration Catalog on the galaxy map.
- **Inara**: the settings are there, but profile sync is not built yet. Frontier's Companion API is not used.

Uploads are always opt-in. API keys are encrypted for your Windows account (DPAPI) and stay on your computer.
ED Vektor never changes anything in the game's folder or settings.

Lists: clicking a system, station or commodity name copies it to the clipboard. Press **Ctrl+K** anywhere to jump
to a page by name.

## Download

Ready-made Windows builds are on the [Releases](https://github.com/weeruz/elite-dangerous-helper-app/releases) page.
Unzip and run `EDVektor.exe`; it does not need .NET installed.

Run Elite Dangerous in **Borderless** mode (Options › Graphics › Display) if you want to use the overlays: exclusive
full screen never shows other windows on top of the game.

## Building from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet run --project src/EdVektor.App -c Release
```

Run the tests with:

```bash
dotnet test EdVektor.slnx
```

Ctrl+C in the terminal closes the app.

The app is built with C# / .NET 10 and [Avalonia](https://avaloniaui.net/). Windows is the main platform and the only
one releases are built for. On Linux the app finds the journal in Steam's Proton folder, but Windows-only parts
(click-through overlays, Windows voices, encrypted keys) are limited there.

### Keyboard shortcuts

| Keys | Does |
|---|---|
| Ctrl+K | Quick switcher: type part of a page name, arrows, Enter |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous page (also Ctrl+PgDn / Ctrl+PgUp) |
| Alt+Left / Alt+Right | Back / forward (also the mouse side buttons) |
| Ctrl+B | Collapse or expand the menu |

### Where the app keeps its data

- Settings and saved state: `%APPDATA%\EDVektor` (Linux: `~/.config/EDVektor`).
- The KittenTTS voice, if you download it: `%LOCALAPPDATA%\EDVektor\voice`.

The journal is read from `%USERPROFILE%\Saved Games\Frontier Developments\Elite Dangerous` (found automatically, even
if the folder was moved) and can be changed under System › Settings. The app only reads it.

## Releasing

Push a version tag, with or without a leading `v`:

```bash
git tag v0.1.0
git push origin v0.1.0
```

GitHub Actions runs the tests, builds a self-contained `EDVektor.exe` and attaches it as a zip to a new
[release](https://github.com/weeruz/elite-dangerous-helper-app/releases). The app's version number is taken from the
tag. Tags with a hyphen (for example `v0.1.0-test`) become pre-releases.

If you create the release on GitHub's Releases page instead, the zip is added to it. An existing tag can be built
later under Actions › Release › Run workflow.

## Repository layout

| Path | What it is |
|---|---|
| [src/EdVektor.App/](src/EdVektor.App/) | The app (Avalonia): main window, pages, overlays, theme |
| [src/EdVektor.Journal/](src/EdVektor.Journal/) | Finds and reads the journal and companion files, and the game knowledge built on them. No UI, no network. |
| [src/EdVektor.Services/](src/EdVektor.Services/) | Online services (EDSM, EDDN, Spansh, EDAstro), alerts, accolades and app-missions. No UI. |
| [src/EdVektor.Voice/](src/EdVektor.Voice/) | Spoken alerts: Windows voices and KittenTTS |
| [tests/](tests/) | xUnit tests, run with `dotnet test` |
| [prototypes/OverlayPrototype/](prototypes/OverlayPrototype/) | The prototype that proved the overlay windows work |
| [docs/architecture.md](docs/architecture.md) | Architecture, principles and rules |
| [docs/decisions/](docs/decisions/) | One short document per major decision |

## Licences and credits

The exobiology species prediction is a port of [EDEXO](https://bahuckel.com/projects/edexo-compare) by bahuckel,
licensed under PolyForm Noncommercial 1.0.0, and its data is CC BY-NC-SA 3.0. This is one reason ED Vektor is free
and non-commercial. ED Vektor also uses community data from EDCD (FDevIDs), EDEngineer, EDDiscovery, EDAstro and
others. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and the [licenses/](licenses/) folder; both ship in the
release zip.

Elite Dangerous and its content are © Frontier Developments plc.
