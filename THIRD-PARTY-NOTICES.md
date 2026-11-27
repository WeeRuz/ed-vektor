# Third-party notices

ED Vektor is free, non-commercial fan software. It is not affiliated with, endorsed by, or connected to
Frontier Developments plc. Elite Dangerous, its logos, artwork, game content and the names of its species are
© Frontier Developments plc.

## EDEXO: the exobiology prediction

The species prediction (`src/EdVektor.Journal/Exo/`) is a port of EDEXO's model, by way of Elite Nexus's port.

Required Notice: Copyright (c) 2026 bahuckel (https://bahuckel.com/projects/edexo-compare)

- **Code**: the ported code is licensed under the PolyForm Noncommercial License 1.0.0 with EDEXO's additional
  permissions (streams and videos; donations without paywalls). Full text: [licenses/EDEXO-LICENSE.txt](licenses/EDEXO-LICENSE.txt).
  It may only be used for non-commercial purposes. ED Vektor is and will stay free, with no paid versions or features.
- **Data**: `src/EdVektor.Journal/Exo/edexo-db.json` is built from EDEXO's data and is licensed under
  [CC BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/)
  ([licenses/EDEXO-DATA-LICENSE.txt](licenses/EDEXO-DATA-LICENSE.txt)). Anything built from it must carry the same licence.
- EDEXO's data stands on the work of:
  - **EDAstro** ([edastro.com](https://edastro.com)) by CMDR Orvidius: region species counts, sector names, nebula and
    Guardian coordinates, rarity, the genus prior and the genus body split, under CC BY-NC-SA 3.0;
  - **Spansh** ([spansh.co.uk](https://spansh.co.uk)): the species profiles and the genus chances;
  - **EDSM** ([edsm.net](https://edsm.net)): body records and codex data, reused with credit for non-commercial use;
  - **EDDN** ([EDCD](https://github.com/EDCD/EDDN)) and its archive **EDGalaxyData** by CMDR Bravada Cadelanne:
    the measured temperature ranges, exclusions and colour-star tables;
  - **ED-DSN** ([ed-dsn.net](https://ed-dsn.net)): the colour-variant tables.
- No species photographs from EDEXO are included.

## Commodity names (FDevIDs)

`src/EdVektor.Journal/Data/commodity.csv` and `rare_commodity.csv` come unchanged from EDCD's
[FDevIDs](https://github.com/EDCD/FDevIDs): the game's own commodity ids, symbols, names and categories, collected by
the community. The repository declares no licence; EDCD treats the data as free for all to use. Thanks to EDCD.

## Ship and module names (FDevIDs)

`src/EdVektor.Journal/Data/outfitting.csv` and `shipyard.csv` come unchanged from EDCD's
[FDevIDs](https://github.com/EDCD/FDevIDs): the game's own module and ship ids, symbols, names, classes and ratings.
Commander › Hangar uses them to name ships and modules. Same terms as the commodity names above.

## Engineering data (EDEngineer, EDDiscovery, FDevIDs)

Commander › Engineering reads its blueprints, experimental effects and engineers from
`src/EdVektor.Journal/Engineering/engineering.json`, converted from:

- **EDEngineer** ([msarilar/EDEngineer](https://github.com/msarilar/EDEngineer)) by Max: blueprint recipes and effects per
  grade, the engineers per blueprint, experimental effects and their costs. MIT licence:
  [licenses/EDEngineer-LICENSE.txt](licenses/EDEngineer-LICENSE.txt).
- **EDDiscovery** ([EDDiscovery/EliteDangerousCore](https://github.com/EDDiscovery/EliteDangerousCore)) by the EDDiscovery
  development team: the journal names of blueprints and effects, engineer locations and requirements, and the names and
  grades of the Thargoid-war materials. Apache License 2.0: [licenses/EDDiscovery-LICENSE.txt](licenses/EDDiscovery-LICENSE.txt).
  Changed by converting to JSON and merging with EDEngineer's data, with a few corrections checked against the game.
- **FDevIDs** (EDCD): `src/EdVektor.Journal/Data/material.csv` and `microresources.csv` unchanged (material and on-foot good ids, grades, trader families and names), and
  the engineers' ids and markets. Same terms as the commodity names above.

## Galaxy region map

The galaxy region data inside `edexo-db.json` is from
[EliteDangerousRegionMap](https://github.com/klightspeed/EliteDangerousRegionMap) by Ben Peddell, under the MIT
licence: [licenses/region-map-LICENSE.txt](licenses/region-map-LICENSE.txt).
It is also what draws the named regions on the galaxy map (Scanners › Galaxy map).

## Galactic Exploration Catalog (EDAstro)

The galaxy map's points of interest come from the
[Galactic Exploration Catalog](https://edastro.com/gec/) on EDAstro.com by CMDR Orvidius and its contributors,
licensed under [CC BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/). The app reads them from
EDAstro's API (`edastro.com/gec/json/all`) at most once a week and keeps a copy in the app's data folder
(`gec-pois.json`). Nothing from the catalog is bundled with the app. The names, categories and summaries are shown as
EDAstro gives them, with a link to each entry's page and the credit on the map page.

## The voice (KittenTTS, sherpa-onnx, espeak-ng)

- **sherpa-onnx** ([k2-fsa/sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)), the speech engine inside the app,
  with **ONNX Runtime** ([microsoft/onnxruntime](https://github.com/microsoft/onnxruntime)): Apache License 2.0 and
  MIT. They ship inside the exe.
- **KittenTTS** ([KittenML/KittenTTS](https://github.com/KittenML/KittenTTS)) v0.8, the voice model and its eight
  voices: Apache License 2.0. It is not bundled: the app downloads sherpa-onnx's build of it from GitHub when you ask
  it to (System › Alerts › Voice) and keeps it in `%LOCALAPPDATA%\EDVektor\voice`, with the model's own LICENSE file beside it.
- **espeak-ng** ([espeak-ng/espeak-ng](https://github.com/espeak-ng/espeak-ng)) works out how to say every word for
  KittenTTS (system names too). It is part of the sherpa-onnx 1.x library and its data comes with the download.
  espeak-ng is licensed under the GNU GPL v3.
- **SharpZipLib** ([icsharpcode/SharpZipLib](https://github.com/icsharpcode/SharpZipLib)), to unpack the download: MIT.
