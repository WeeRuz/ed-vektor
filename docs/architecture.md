# ED Vektor: architecture and rules

This document describes how ED Vektor is put together, the principles it is built on and the rules every change must
follow. Larger choices have their own write-up under [decisions/](decisions/).

## Background
- ED Vektor is written from scratch. The working name was "Elite Dangerous Helper App" (`EdHelper`).
- An earlier app by the same author, Elite Nexus (Rust + egui), is used **as a reference only**: to understand the
  game's data, which problems are already solved and where the pitfalls are. Ideas and techniques may be reused, but
  are rewritten for ED Vektor. Nothing is copied over unless the author explicitly asks for it, and anything that is
  gets listed under [Moved over from Elite Nexus](#moved-over-from-elite-nexus) at the end.
- Language and UI framework: **C# / .NET 10 + Avalonia** (decided 2026-11-19, see
  [decisions/0001-language-and-ui-framework.md](decisions/0001-language-and-ui-framework.md)).

## What the app does
A desktop app that follows Elite Dangerous while you play, through the game's own local files, and gathers what you
would otherwise need several tools and websites for.

Data sources:
- **Journal files** (`Journal.*.log`, one JSON event per line) and **companion files** (`Status.json`,
  `NavRoute.json`, `Market.json`, `Cargo.json`, `ModulesInfo.json`, `Outfitting.json`, `Shipyard.json`,
  `Backpack.json`, `ShipLocker.json`, `FCMaterials.json`). This is the core, and it works fully offline.
- **Online services** (optional): Spansh (planners, look-ups), EDSM, EDDN (live market and system data), Inara
  (profile sync), EDAstro. Frontier's Companion API is not used.

## Architecture principles
1. **Layers with a clear direction of dependency.**
   - *Journal* reads and parses the files into typed events. No UI, no network.
   - *Game knowledge* is static data: ships, modules, materials, exobiology, exploration values, ranks.
   - *Model / state* is a pure state machine that takes events and builds up the player's situation (location, ship,
     cargo, missions, exploration...). Deterministic, and easy to test by replaying a journal.
   - *Services* are network, storage and external APIs, each on its own.
   - *UI* reads the state and shows it. It never changes it directly.
2. **The UI never blocks.** File I/O, storage and HTTP run in the background; the UI picks up results when they are ready.
3. **History and live are kept apart.** Old journals are read to build up the state, but only new live events may raise
   alerts or be sent on to online services.
4. **Tolerant parsing.** Unknown or missing fields in the game's data are ignored and never crash the app. The game
   changes its formats between updates.
5. **Replay as a test method.** A recorded journal can be replayed against the model to test and debug without the game running.
6. **Honest interfaces.** Show where data comes from and what it cannot show.
7. **Simple surface, hidden depth.** Sensible defaults from the player's situation, advanced settings in a collapsed section.
8. **Online services can fail.** EDSM and Spansh may be down or slow; the app backs off and gives up after three tries
   instead of hanging.

## Hard rules
- Uploading to online services is always **opt-in**, and only live events are sent. History is never uploaded.
- The app never changes anything in the game's folder or settings unless the user explicitly clicks to do so, and the
  original can always be restored. The journal folder is only ever read.
- API keys are stored protected and are never committed. Neither are databases, logs or user data.
- Read up on an online service before building the integration; documentation and reality sometimes differ
  (especially for EDDN).
- Everything the user sets up (routes, planner forms and results, page state) is saved and restored on restart.
- ED Vektor is free and non-commercial, with no paid versions or features (also required by the EDEXO licence, see
  [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)).

## Platforms
The game runs on Windows, and on Linux through Proton/Wine. Releases are built for Windows x64. The journal folder is:
- Windows: `%USERPROFILE%\Saved Games\Frontier Developments\Elite Dangerous`
- Linux (Steam/Proton): `<steamapps>/compatdata/359320/pfx/drive_c/users/steamuser/Saved Games/Frontier Developments/Elite Dangerous`

## Open questions
1. ~~**Language and UI framework.**~~ Decided: C# / .NET + Avalonia, see
   [decisions/0001-language-and-ui-framework.md](decisions/0001-language-and-ui-framework.md).
2. **Scope of the first public release.**
3. **Local galaxy database**, or only look-ups against online APIs (with a local cache, as now)?
4. **Platforms.** Windows only, or Linux (and macOS) releases too?
5. **Licence** for the repository (private for now; open source later?).

## Repository layout
```
README.md                    what the app is, how to build and release it
EdVektor.slnx                solution file (opens in Visual Studio / Rider / VS Code)
src/
  EdVektor.App/              the app (Avalonia): main window, pages, overlays, theme
    Navigation/              the list of pages (Section.cs) and the quick switcher
    ViewModels/              state for the window and the pages
    Views/                   XAML views
    Controls/                shared controls (card columns, toasts, copy on click...)
    Overlays/                the in-game overlay windows
    Theme/                   the Vektor theme (Theme.axaml: colours, shapes, fonts, icon line) and control styles (Styles.axaml)
    Services/                settings (JSON in the app data folder), the journal service that follows the journal live,
                             and the services behind each page
    Assets/                  own icons (Icons.axaml, drawn by tools/icons/build_icons.py) and fonts (Tomorrow, Share Tech Mono; OFL)
  EdVektor.Journal/          the journal layer: find the folder, read the files, describe the events, game knowledge. No UI, no network.
  EdVektor.Services/         online services, settings, encrypted keys, alerts, accolades, Vektor Missions. No UI.
  EdVektor.Voice/            spoken alerts: Windows voices (SAPI) and KittenTTS via sherpa-onnx
tests/
  EdVektor.Journal.Tests/    tests for the journal layer (xUnit), run with `dotnet test`
  EdVektor.Services.Tests/   tests for the services layer
tools/icons/                 scripts that draw the icons and the logo
prototypes/                  stand-alone prototypes (OverlayPrototype)
docs/
  architecture.md            this document
  decisions/                 one short decision record per major choice
  research/                  notes on journal formats and online services
```
Each layer is its own .NET project under `src/` so it can be tested without a UI. Tests live in `tests/`.

### The journal
- The folder is found automatically: Windows "Saved Games" (`Saved Games\Frontier Developments\Elite Dangerous`, even
  if the folder was moved), and on Linux Steam's Proton folder in every Steam library. It can be changed under
  Settings; the choice is saved in `%APPDATA%\EDVektor\settings.json` (Linux `~/.config/EDVektor/`). Settings from the
  old name (`EdHelper`) are copied over on first start.
- The whole history is read in the background when the app starts, then the folder is checked every second for new
  lines and new files. A line the game is still writing waits until the next read.
- Only the timestamp, event name and position of each line are kept in memory; the full JSON is read from the file
  when it is needed.
- Broken lines are skipped, unknown fields are ignored.
- Status in the header: Live (the game is writing, last event within 10 minutes and not Shutdown), Offline, Loading or No journal.

### The main window
- Borderless: no Windows title bar. The header and the top of the menu act as the title bar (drag to move,
  double-click to maximise). Own buttons for minimise, maximise and close. Windows handles the border, shadow,
  resizing and Aero Snap. Window position and size are remembered.
- The menu holds the pages in groups (Cockpit, Scanners, Economy, Commander, Records, Accolades, System). The menu
  style is a setting (Tabs, Rail or Dock). It collapses to an icon strip with Ctrl+B, or by itself when the window is narrow.
- Quick switcher with Ctrl+K: type part of the name, arrow keys, Enter.
- Ctrl+Tab / Ctrl+Shift+Tab (and Ctrl+PgDn/PgUp) go to the next/previous page. Alt+Left/Right and the mouse side
  buttons go back/forward in the history.
- Pages are added in `Navigation/Section.cs`. Each page has its own view model, kept for the session. Pages are
  prepared in the background during start-up so they open without delay.

### The status bar
- Shows CMDR and system, credits, unsold cartographic and exobiology data, and a light per online service (EDSM,
  Spansh, Inara, EDDN) with counters: arrow up = uploads the service accepted, arrow down = messages received,
  struck-through ring = rejected. EDDN also has pause/resume. The counters cover the current run.
- The placement is chosen under Settings: Bottom (default, below the dock in Dock mode), Top (below the top bar),
  Side (a column on the right) or Off. Saved as `StatusBarPlacement` in settings.json.
- Credits: `LoadGame` gives the balance, known buy/sell events change it, and `Balance` in `Status.json` wins when present.
- Unsold cartography: the value is estimated per body from `Scan` and `SAAScanComplete` with the community's formula
  (`EdVektor.Journal/ExplorationValue.cs`); reset per system when sold, and entirely on `Died`.
- Unsold exobiology: each `ScanOrganic` with `Analyse` counts the species' base value (`ExobiologyValue.cs`), ×5 if
  the body's `Scan` had `WasFootfalled: false` (first footfall); reset on `SellOrganicData` and `Died`.
- Cartography counts first discovered (`WasDiscovered: false`, ×2.6) and first mapped (`WasMapped: false`, a higher
  mapping factor); the counts are shown in the tooltip.
- The services report through `Services/ApiActivity.cs` (`ApiChannel`, which implements `IServiceReporter`). Without a
  client, a service shows what is set up: "Turned off", "Needs setup" or "Not connected". The environment variable
  `EDVEKTOR_DEMO_API=1` starts simulated traffic to see the bar at work.

### Connections (online services)
- Inara sync (`Services/Inara`): send only, appName `EDVektorWeeRuz` (the name Inara approved; never change it).
  Events are collected while playing (newest "set" event per key, all "add" events) and sent as one batch when the
  journal says Shutdown, only if the session lasted over 5 minutes of game time and the last batch went at least
  5 minutes earlier. Waiting events live in `%APPDATA%\EDVektor\inara-sync.json`. Inara down: 3 tries, then the
  batch waits for the next quit or app start. A refused key stops sending until the settings change.
- The page has one card per service: EDDN (receive the feed, share my data, pause, test mode), EDSM (sync the journal
  with CMDR name and API key, look-ups), Inara (profile sync with API key, developer mode),
  Spansh (routes and look-ups) and EDAstro. Frontier's Companion API is left out for now; its addresses stay in
  `ServiceEndpoints` so it is easy to add later. Everything that uploads is off until the player turns it on; only
  read-only services (the EDDN feed, EDSM and Spansh look-ups) are on from the start.
- The choices are saved under `Accounts` in settings.json. API keys and tokens are encrypted with DPAPI for the
  Windows account (`dpapi:` + base64, `SecretBox`); other systems have no DPAPI, so there they are saved as `b64:` and
  the file is made readable only by the user.
- `src/EdVektor.Services` (no UI): `AccountSettings` (what is saved), `ServiceConfig` (the choices with decrypted keys,
  immutable; `State(id)` says on/off/missing something), `SoftwareIdentity` (the name "ED Vektor" the services see,
  User-Agent; test builds send to EDDN's test schemas), `ServiceEndpoints` (the addresses), `IServiceClient` /
  `IServiceReporter` and `ServiceHub`.
- `ServiceHub` reads the journal lines on its own thread. The history (from the latest `Fileheader`) only builds up
  `GameContext` (CMDR, game version, system, station, ship, crew); only live events are sent to the clients, as
  `LiveEvent` with parsed JSON and the state right after the event.
- **EDSM** (`Edsm/EdsmClient.cs`): the journal is sent unchanged with EDSM's six `_` fields, minus the events on EDSM's
  discard list (fetched every 6 hours, with a built-in list as fallback). Batches are sent right after a jump or
  docking, otherwise after 10 s of silence or 100 events. Only the Live galaxy (4.x), never beta or as crew. A wrong
  key stops sending until the settings change. "Check" calls `get-credits`, which needs the key.
- **EDDN** (`Eddn/EddnMessages.cs`, `EddnClient.cs`): journal/1 (Docked, FSDJump, Scan, Location, SAASignalsFound,
  CarrierJump), fssdiscoveryscan, fssallbodiesfound, fssbodysignals, navbeaconscan, scanbarycentre, codexentry,
  navroute, commodity, outfitting, shipyard, approachsettlement, scanorganic, dockinggranted and dockingdenied.
  StarSystem/StarPos are only added when the event's SystemAddress matches the latest jump. Gzip, one message at a
  time with 400 ms between them; 400/403/413/426 are never retried. Checked against EDDN's schemas with a real
  commander's journals (4,183 messages, all valid). Not yet: fsssignaldiscovered, fcmaterials.
- **The EDDN feed** (`Eddn/EddnListener.cs`): ZeroMQ SUB (NetMQ) to `tcp://eddn.edcd.io:9500`, zlib-compressed JSON
  messages, /test messages ignored. 90 s of silence gives a new connection (waiting 5 s up to 5 min).
  `MessageReceived` is the hook for pages that want market data (the price book behind Market). Started and stopped by
  `EddnClient` according to the setting "Receive the live feed" and pause. Pausing stops only the incoming feed;
  uploads carry on.
- **Reporting** (`IServiceReporter`): `Uploaded` (accepted), `Rejected` (rejected for good, with the service's answer,
  e.g. EDDN's "FAIL: ..."), `Failed` (will be retried), `Queued` (waiting), `DataReceived` (incoming). `ApiChannel` in
  the app counts and keeps a log (at most 50 lines, accepted ones merged) shown in the status bar and in the panel
  "Activity this session" at the bottom of each service card. EDDN's test mode can be turned off once the panel shows
  accepted messages and no rejected ones.
- Spansh has no upload API; Spansh reads EDDN. Sharing to EDDN is therefore the way to reach Spansh (and Inara, EDSM
  and others).
- EDSM catches up on what was missed: the last accepted event is saved in `%APPDATA%\EDVektor\edsm-sync.json` (file,
  position, time). When the history has been read at start-up, everything after it is sent (`ICatchUpClient`, at most
  20,000 events), with the game state rebuilt from the start of that session. The first time sync is turned on, it
  starts from that moment; turning sync off forgets the position. Whatever was not sent when the app closed is
  therefore sent next time.
- EDDN only sends what happens live (EDDN's rule: old data can overwrite newer data at the receivers). Unsent messages
  are saved in `eddn-queue.json` when the app closes and sent at the next start if they are at most a day old.
- A client is built by implementing `IServiceClient` and registering it in `ServiceHub`; it gets the settings at start
  and on every change, and only live lines from the journal (never the history). The "Check" button calls
  `CheckAsync`. `Connections` in the app ties together the saved choices, the hub, the status bar and the journal.

## Way of working
- One logical change per commit, subject line in the imperative.
- Code, comments and documents in English. UI labels in English, using the game's own terms.
- No obsolete or deprecated APIs; builds should be free of warnings.
- Larger choices are written down in `docs/decisions/` so it is clear why something became the way it is.

## Moved over from Elite Nexus
- The rule for notable bodies (valuable world classes, terraformables, gas giants...) in
  `src/EdVektor.Journal/NotableRules.cs`, kept as it was.
