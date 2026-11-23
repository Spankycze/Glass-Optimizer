## 17.87.0 - 23. 11. 2026, Dávka 83: vymazání Event Logu je jedno EvtClearLog (vydáno jako 17.86.0)

- Dávka 66 převedla výčet kanálů, ale mazání zůstával jeden `wevtutil.exe cl`
  na kanál – úklid proto stál stovky procesů. Byl to poslední větší spravovaný
  subprocess-loop v produkční cestě.
- `wevtutil cl` bez `/bu:` je jediné `EvtClearLog(None, channel, NULL, 0)`.
  Nový export `spanky_clear_event_log` vrací Win32 verdikt jako číslo;
  `-1` = „neodpověděl jsem“ (prázdné jméno, NUL, >255 jednotek) → wrapper
  vrací `false` a fallback na nástroj zůstává, nikdy se nepočítá jako vymazáno.
- Sonda `devtools/probe-event-log-clear-native.ps1` nad 317 kanály s
  `RecordCount = 0` (sweep nemá co zničit), obě cesty nad týmž seznamem:
  **0 rozdílů ve verdiktu**, 315/315 odmítnutí se **stejným kódem 5** (bez
  elevace), 2 úspěchy shodně, po sweepu všech 317 stále prázdných. Neexistující
  kanál 15007 na obou stranách. Čas 150 ms (p50 0,44) proti 4 181 ms
  (p50 12,89) = **27,94×**, o 317 spuštění procesu méně.
- Crate 13.9.0, runtime ABI `0x000D3100` (`EventLogClearAbi`), jádro
  `46305DB3970DC964ABB501E5EEB9AB268182096D4501E8E4649A98392B2AB6BD`, 669 696 B.
  `cargo fast-check` čistý, `clippy` bez varování, build-fast 35,78 s.
- Vydáno a nainstalováno jako **17.86.0** (commit `2cf21fa`): brána 136,61 s,
  instalátor SHA `E1610065…4B346A`, EXE i RuntimeHost `17.86.0.0`, HKLM `17.86.0`,
  jádro v Program Files stejné jako v `src/.../Native`. CoreTests 116/116,
  QualityTests 43/43.

## Dávky 72-82 (17.76.0-17.85.0) – zkráceně

- 82 / 17.85.0 (`af030b8`): `Package.DisplayName` se maršaluje znovu pro každý
  objekt projekce (36-40 ms teplý, 111-131 ms studený nad 81 balíčky). Hodnota
  z AppModel Repository se rozbaluje `shlwapi!SHLoadIndirectString` novým
  exportem; fail-closed – bez `ms-resource:` prefixu, jinak autoritou zůstává
  projekce. 59/81 přijato, 0 přijatých rozdílů, 131 → 45 ms studený.
  ABI `0x000D3000`, jádro `ECC42C82…965BBB` / 669 184 B.
- 81 / 17.84.0 (`fb0bab9`): kořen balíčku z `PackageRootFolder` v AppModel
  Repository místo `InstalledLocation` (0,85 ms/bal), guard na `AppxManifest.xml`
  (2 balíčky mimo store → fallback). 79/81 shodných kořenů, 81/81 cest k ikoně,
  miss pasáž 249 → 209 ms. Žádné nové ABI.
- 80 / 17.83.0 (`a2559f4`): `PlanLogos` četla `InstalledLocation` a `Package.Id`
  dvakrát; 275 → 191 ms studený, alokace 495 096 → 338 128 B, 0 rozdílů.
- 79 / 17.82.0 (`64e2116`): RuntimeHost publish v bráně vždy spadl na `MSB3030`
  (P2R na Core i s `BuildProjectReferences=false`); brána nyní kopíruje čerstvé
  Core (`RELEASE_HOST_CORE_SEEDED`), `RELEASE_HOST_PUBLISH_MS 3966 → 846`.
- 78 / 17.81.0 (`642d200`): `spanky_try_set_interface_mtu` pro IPv4 padal vždy
  (`GetIpInterfaceEntry` vrací legacy `SitePrefixLength=64`, zápis >32 = chyba
  87). Při AF_INET se posílá nula; důkaz idempotentní sondou.
- 77 / 17.80.0: `DebloatSearch.Normalize` memozi složení bez diakritiky
  (limit 4096) – 0,49 ms a 235 543 B na kláves → 0,07-0,09 ms, verdikty
  2 100/2 100. Není port – přes FFI by se kopírovaly texty.
- 76 / 17.79.0: DF test modernizátoru bez `ping.exe` (6,2 s → 0, 1 026 → 4 ms),
  read-back a vrácení hodnoty v `finally`.
- 72-75 / 17.76.0-17.78.0: úklid diagnostiky (45 markerů, 147,4 MB), bílé
  bliknutí při otevírání/zavírání (`hbrBackground` třídy `Win32Window`),
  zbylí read kandidáti uzavřeni měřením.

## Still open

- Produkční `debloat.log` nedokáže rozlišit ~10 ms na inventurním pasu
  (rozptyl 41-53 ms); příští měřitelná dávka musí mít efekt řádově větší nebo
  důkaz v kompilované sondě.
- Read strana je měřeně uzavřená: 68 zdroj, 69 produkční časy, 71 davkové
  procesy, 75 zbylí kandidáti, 76 nástrojová strana, 80 dvojí čtení, 81 kořen,
  82 název. V miss pasáži zbývá ~209 ms: `PublisherDisplayName` (3 ms, mimo
  registr), 21 resource-map fallbacků a psaní na disk (1-5 ms).
- Dávkou 83 je uzavřený i poslední spravovaný subprocess-loop (Event Log).
  Zbylé nástroje jsou produkt nebo bezpečnostní brána: `winget` (659 s v
  produkčních logech, struktura jen v jeho COM API), `dism`/`sfc`/`takeown`/
  `icacls`/`fsutil`/`netsh` servicing, `tar` výčet jako guard před extrakcí
  ovladačů. Jejich mutace se nedají dokázat bez živého zásahu, který pravidla
  zakazují; registry mutace zůstávají na trvanlivém zápisu (6,7 µs zápis proti
  1 550 µs zápis souboru).
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  v `finally` zatím spuštěna nebyla (důkaz je idempotentní zápis).
- GTweak zůstává; strážné brány, čtecí cesty i ochranná omezení se nemění,
  žádné živé odinstalace.
- Vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91×,
  65 selhání `Missing --worker-out` s `Environment.Exit(70)`, `CrashDumpService`
  bez retenčního okna.
- Žádná nová diagnostická UI; dávky 76-83 mění jen rozhodovací, čtecí,
  sestavovací nebo mazací cestu.
