# ED Vektor – strukturplan

Appen heter **ED Vektor** (hette tidigare arbetsnamnet Elite Dangerous Helper App / EdHelper). Detta dokument ersätter `elite-nexus-struktur.md` som styrdokument. Det gamla dokumentet ligger kvar som beskrivning av den förra appen (Elite Nexus).

## Utgångspunkt
- Appen byggs **helt ny från grunden**. Ingen kod, struktur eller filnamn tas över från Elite Nexus som standard.
- Elite Nexus (Rust + egui, källkoden i `EliteNexus-main.zip`) är **endast referens**: för att förstå spelets data, vilka problem som redan är lösta och vilka fallgropar som finns.
- Tekniker och lösningsidéer får återanvändas, men skrivs om i den nya appen.
- **Undantag:** när WeeRuz uttryckligen säger att något ska flyttas över i princip rakt av, görs det. Det noteras då under "Överflyttat från Elite Nexus" längst ner, med vad och varför.
- Kodspråk och GUI-ramverk: **C# / .NET + Avalonia** (beslutat 2026-11-19, se [decisions/0001-sprak-och-ramverk.md](decisions/0001-sprak-och-ramverk.md)).

## Vad appen ska göra (övergripande)
En desktop-app som följer Elite Dangerous medan man spelar, genom spelets egna lokala filer, och samlar det man annars behöver flera verktyg och webbplatser för. Exakt omfång för första versionen bestäms tillsammans (se Öppna beslut).

Datakällor som finns att tillgå:
- **Journalfiler** (`Journal.*.log`, en JSON-händelse per rad) och **companion-filer** (`Status.json`, `NavRoute.json`, `Market.json`, `Cargo.json`, `ModulesInfo.json`, `Outfitting.json`, `Shipyard.json`, `Backpack.json`, `ShipLocker.json`, `FCMaterials.json`). Detta är kärnan och fungerar helt offline.
- **Externa tjänster** (valfria): Spansh (planerare, sökning), EDSM, Inara, EDDN (marknads- och systemdata i realtid), Frontiers CAPI.

## Arkitekturprinciper (språkoberoende)
Lärdomar från Elite Nexus som är värda att bygga vidare på, oavsett språk:

1. **Lager med tydlig beroenderiktning.**
   - *Journal* – läser och tolkar filerna till typade händelser. Ingen GUI, inget nätverk.
   - *Spelkunskap* – statisk data (skepp, moduler, material, exobiologi, utforskningsvärden, ranker).
   - *Modell/tillstånd* – en ren tillståndsmaskin som tar händelser och bygger upp spelarens läge (plats, skepp, last, uppdrag, utforskning …). Deterministisk och lätt att testa genom att spela upp en journal.
   - *Tjänster* – nätverk, databas, externa API:er. Var för sig.
   - *UI* – läser tillståndet och visar det. Ändrar det aldrig direkt.
2. **UI blockeras aldrig.** Fil-I/O, databas och HTTP körs i bakgrunden; UI hämtar resultat när de är klara.
3. **Historik och live hålls isär.** Gamla journaler läses in för att bygga upp tillståndet, men bara nya live-händelser får ge larm eller skickas vidare till externa tjänster.
4. **Tålig inläsning.** Okända eller saknade fält i spelets data ska ignoreras, aldrig krascha appen. Spelet ändrar format mellan uppdateringar.
5. **Uppspelning som testmetod.** En inspelad journal ska kunna spelas upp mot modellen för att testa och felsöka utan att spelet körs.
6. **Ärliga gränssnitt.** Visa varifrån data kommer och vad den inte kan visa.
7. **Enkel yta, dold djup.** Vettiga standardval från spelarens läge, avancerade inställningar bakom en ihopfälld sektion.

## Hårda regler
- Uppladdning till externa tjänster är alltid **opt-in**, och bara live-händelser skickas. Historik laddas aldrig upp.
- Appen ändrar aldrig något i spelets mapp eller inställningar utan att användaren uttryckligen klickat för det, och originalet ska alltid kunna återställas.
- API-nycklar sparas skyddat (OS:ets nyckelförråd) och committas aldrig. Inte heller databaser, loggar eller användardata.
- Läs på om en extern tjänst innan integrationen byggs; dokumentation och verklighet skiljer sig ibland (gäller särskilt EDDN). `docs/research/` i Elite Nexus är bra referens här.

## Plattformar
Spelet körs på Windows och på Linux via Proton/Wine. Om appen ska stödja Linux (och macOS) från början påverkar det valet av språk och ramverk. Journalmappen ligger på olika ställen per plattform:
- Windows: `%USERPROFILE%\Saved Games\Frontier Developments\Elite Dangerous`
- Linux (Steam/Proton): `<steamapps>/compatdata/359320/pfx/drive_c/users/steamuser/Saved Games/Frontier Developments/Elite Dangerous`

## Öppna beslut (diskuteras härnäst)
1. ~~**Språk och GUI-ramverk.**~~ Beslutat: C# / .NET + Avalonia, se [decisions/0001-sprak-och-ramverk.md](decisions/0001-sprak-och-ramverk.md).
2. **Omfång för första versionen.** Vilka sidor/funktioner först (t.ex. översikt, navigation/rutt, utforskning, exobiologi, marknad, engineering, flotta, uppdrag, carrier, kolonisering, mining).
3. **Datakällor från start.** Bara journalen, eller även Spansh/EDSM/Inara/EDDN?
4. **Lokal galaxdatabas** (som i Elite Nexus) eller bara uppslag mot externa API:er?
5. **Plattformar från start.** Bara Windows, eller Windows + Linux direkt?
6. **Overlay i spelet** – ska det finnas med, och i så fall när?
7. **Licens och synlighet** för repot (privat nu; öppen källkod senare?).

## Repostruktur
```
README.md                    kort beskrivning, hur man kör appen
EdVektor.slnx                solution-fil (öppnas i Visual Studio / Rider / VS Code)
src/
  EdVektor.App/              själva appen (Avalonia): huvudfönster, sektioner, tema
    Navigation/              listan över sektioner och snabbsökningen
    ViewModels/              tillstånd för fönster och sektioner
    Views/                   XAML-vyer
    Theme/                   temat Vektor (Theme.axaml: färger, former, typsnitt, ikonlinje) och kontrollstilar (Styles.axaml)
    Services/                inställningar (JSON i app-datamappen) och journal-tjänsten som följer journalen live
    Assets/                  egna ikoner (Icons.axaml, ritas i tools/icons/build_icons.py) och typsnitt (Fonts: Tomorrow, Share Tech Mono; OFL)
  EdVektor.Journal/          journal-lagret: hitta mappen, läsa filerna, beskriva händelser. Ingen GUI, inget nätverk.
  EdVektor.Services/         externa tjänster: inställningar, krypterade nycklar, gränssnitt för klienterna. Ingen GUI.
tests/
  EdVektor.Journal.Tests/    tester för journal-lagret (xUnit), körs med `dotnet test`
  EdVektor.Services.Tests/   tester för tjänstelagret
prototypes/                  fristående prototyper (t.ex. OverlayPrototype)
docs/
  struktur.md                detta dokument
  decisions/                 ett kort beslutsdokument per större val
  research/                  egna anteckningar om journalformat och externa tjänster
```
Lagren ovan (journal, spelkunskap, modell, tjänster) blir egna .NET-projekt under `src/` när de skrivs, så att de kan testas utan GUI. Tester hamnar i `tests/`.

### Journalen
- Mappen hittas automatiskt: Windows "Sparade spel" (`Saved Games\Frontier Developments\Elite Dangerous`, även om mappen flyttats), på Linux Steams Proton-mapp i alla Steam-bibliotek. Kan ändras under Settings; valet sparas i `%APPDATA%\EDVektor\settings.json` (Linux `~/.config/EDVektor/`). Inställningar från det gamla namnet (`EdHelper`) kopieras över vid första start.
- Hela historiken läses i bakgrunden när appen startar, sedan kontrolleras mappen varje sekund efter nya rader och nya filer. En rad som spelet håller på att skriva väntar till nästa läsning.
- Bara tidsstämpel, händelsenamn och var raden ligger hålls i minnet; full JSON läses från filen när den behövs.
- Trasiga rader hoppas över, okända fält ignoreras.
- Status i sidhuvudet: Live (spelet skriver, senaste händelsen inom 10 min och inte Shutdown), Offline, Loading eller No journal.

### Huvudfönstret
- Ramlöst: ingen Windows-titelrad. Sidhuvudet och toppen av menyn fungerar som titelrad (dra för att flytta, dubbelklicka för att maximera). Egna knappar för minimera, maximera och stäng. Windows sköter kant, skugga, storleksändring och Aero Snap.
- Meny till vänster med sektionerna i grupper (Cockpit, Exploration, Economy, Commander, Records, System). Fälls ihop till en ikonlist med Ctrl+B eller automatiskt när fönstret är smalt.
- Snabbsökning med Ctrl+K: skriv en del av namnet, piltangenter, Enter.
- Ctrl+Tab / Ctrl+Shift+Tab (och Ctrl+PgDn/PgUp) går till nästa/föregående sektion. Alt+vänster/höger och musens sidoknappar går bakåt/framåt i historiken.
- Sektioner läggs till i `Navigation/Section.cs`. Varje sektion har en egen vy-modell som behålls under sessionen.

### Statusfältet
- Visar CMDR och system, credits, osåld kartografisk data och exobiologi, en ut/in-lampa per extern tjänst (EDSM, Spansh, Inara, EDDN) med räknare: pil upp = uppladdningar som tjänsten godkänt, pil ned = mottagna meddelanden, överstruken ring = avvisade. EDDN har även paus/återuppta. Räknarna gäller den här körningen.
- Placering väljs under Settings: Bottom (standard, under dockan i Docka-läget), Top (under topplisten), Side (kolumn till höger) eller Off. Sparas som `StatusBarPlacement` i settings.json.
- Credits: `LoadGame` ger saldot, kända köp/sälj-händelser ändrar det, och `Balance` i `Status.json` gäller när den finns.
- Osåld kartografi: värdet uppskattas per kropp från `Scan` och `SAAScanComplete` med spelcommunityns formel (`EdVektor.Journal/ExplorationValue.cs`); nollställs per system vid försäljning och helt vid `Died`.
- Osåld exobiologi: varje `ScanOrganic` med `Analyse` räknas med artens basvärde (`ExobiologyValue.cs`), ×5 om kroppens `Scan` hade `WasFootfalled: false` (first footfall); nollställs vid `SellOrganicData` och `Died`.
- Kartografi räknar med first discovered (`WasDiscovered: false`, ×2,6) och first mapped (`WasMapped: false`, högre mappningsfaktor); antalen syns i tooltip.
- Tjänsterna rapporterar via `Services/ApiActivity.cs` (`ApiChannel`, som implementerar `IServiceReporter`). Utan klient visar en tjänst vad som är inställt: "Turned off", "Needs setup" eller "Not connected". Miljövariabeln `EDVEKTOR_DEMO_API=1` startar simulerad trafik för att se fältet arbeta.

### Accounts & sync (externa tjänster)
- Sidan har ett kort per tjänst: EDDN (ta emot flödet, dela min data, paus, testläge), EDSM (synka journalen med CMDR-namn och API-nyckel, uppslag), Inara (synka profilen med API-nyckel, developer mode), Spansh (rutter och uppslag) och EDAstro (skicka de händelser de vill ha). Frontiers Companion API är bortvalt tills vidare (WeeRuz 2026-11-20); adresserna finns kvar i `ServiceEndpoints` så det går lätt att lägga till senare. Allt som laddar upp är avstängt tills spelaren slår på det; bara läsande tjänster (EDDN-flödet, EDSM- och Spansh-uppslag) är på från början.
- Valen sparas under `Accounts` i settings.json. API-nycklar och tokens krypteras med DPAPI för Windows-kontot (`dpapi:` + base64, `SecretBox`); andra system har ingen DPAPI, där sparas de som `b64:` och filen görs läsbar bara för användaren.
- `src/EdVektor.Services` (ingen GUI): `AccountSettings` (det som sparas), `ServiceConfig` (valen med öppnade nycklar, oföränderlig, `State(id)` säger på/av/saknar något), `SoftwareIdentity` (namnet "ED Vektor" som tjänsterna ser, User-Agent, testbyggen skickar till EDDN:s test-scheman), `ServiceEndpoints` (adresserna, kollade mot Elite Nexus), `IServiceClient`/`IServiceReporter` och `ServiceHub`.
- `ServiceHub` läser journalraderna på en egen tråd. Historiken (från senaste `Fileheader`) bygger bara upp `GameContext` (CMDR, spelversion, system, station, skepp, crew); bara live-händelser skickas till klienterna, som `LiveEvent` med tolkad JSON och läget direkt efter händelsen.
- **EDSM** (`Edsm/EdsmClient.cs`): journalen skickas oförändrad med EDSM:s sex `_`-fält, utan händelserna på EDSM:s discard-lista (hämtas var 6:e timme, inbyggd lista som reserv). Batchar skickas direkt efter hopp/dockning, annars efter 10 s tystnad eller 100 händelser. Bara Live-galaxen (4.x), aldrig beta eller som crew. Fel nyckel stoppar sändningen tills inställningarna ändras. "Check" anropar `get-credits`, som kräver nyckeln.
- **EDDN** (`Eddn/EddnMessages.cs`, `EddnClient.cs`): journal/1 (Docked, FSDJump, Scan, Location, SAASignalsFound, CarrierJump), fssdiscoveryscan, fssallbodiesfound, fssbodysignals, navbeaconscan, scanbarycentre, codexentry, approachsettlement, scanorganic, dockinggranted och dockingdenied. StarSystem/StarPos läggs bara till när händelsens SystemAddress stämmer med senaste hoppet. Gzip, ett meddelande i taget med 400 ms mellanrum; 400/403/413/426 försöks aldrig igen. Kontrollerat mot EDDN:s scheman med WeeRuz journaler (4 183 meddelanden, alla giltiga). Ännu inte: marknad, outfitting, shipyard, navroute, fsssignaldiscovered, fcmaterials.
- **EDDN-flödet** (`Eddn/EddnListener.cs`): ZeroMQ SUB (NetMQ) mot `tcp://eddn.edcd.io:9500`, zlib-packade JSON-meddelanden, /test-meddelanden ignoreras. 90 s tystnad ger ny anslutning (väntan 5 s upp till 5 min). `MessageReceived` är kroken för sidor som vill ha marknadsdata. Startas och stoppas av `EddnClient` efter inställningen "Receive the live feed" och paus.
- **Rapportering** (`IServiceReporter`): `Uploaded` (godkända), `Rejected` (avvisade för gott, med tjänstens svar, t.ex. EDDN:s "FAIL: ..."), `Failed` (försöks igen), `Queued` (väntar), `DataReceived` (in). `ApiChannel` i appen räknar och håller en logg (max 50 rader, godkända slås ihop) som visas i statusfältet och i panelen "Activity this session" längst ned i varje tjänstkort i Accounts & sync. Testläget för EDDN kan stängas av när panelen visar godkända meddelanden och inga avvisade.
- Spansh har inget uppladdnings-API; Spansh läser EDDN. Att dela till EDDN är alltså vägen till Spansh (och Inara, EDSM m.fl.).
- EDSM tar igen det som missats: senast accepterade händelse sparas i `%APPDATA%\EDVektor\edsm-sync.json` (fil, position, tid). När historiken lästs vid start skickas allt efter den (`ICatchUpClient`, högst 20 000 händelser), med spelläget återuppbyggt från den sessionens början. Första gången sync slås på börjar den från just då; slås sync av glöms platsen. Det som inte hann skickas när appen stängdes skickas därför nästa gång.
- EDDN skickar bara det som händer live (EDDN:s regel: gammal data kan skriva över nyare hos mottagarna). Osända meddelanden sparas i `eddn-queue.json` när appen stängs och skickas vid nästa start om de är högst ett dygn gamla.
- En klient byggs genom att implementera `IServiceClient` och registreras i `ServiceHub`; den får inställningarna vid start och vid varje ändring, och bara live-rader från journalen (aldrig historiken). "Check"-knappen anropar `CheckAsync`. `Connections` i appen kopplar ihop sparade val, hubben, statusfältet och journalen.

## Arbetssätt
- En logisk ändring per commit, ämnesrad i imperativ.
- Kod och kommentarer på engelska; dokument och diskussion får vara på svenska.
- Större val skrivs ner i `docs/decisions/` så att det går att se varför något blev som det blev.

## Överflyttat från Elite Nexus
*(Tomt. Fylls i när WeeRuz uttryckligen ber om att något flyttas över.)*
