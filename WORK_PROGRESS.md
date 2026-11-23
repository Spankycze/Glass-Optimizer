## 17.88.0 - 23. 11. 2026, Dávka 84: komprese NTFS je nativní průchod (vydáno jako 17.87.0)

- `compact /C|/U /S:"root" /I /Q "root\*"` není dávkové API svazku, ale jeden
  `FSCTL_SET_COMPRESSION` na položku. Nový export `spanky_set_ntfs_compression`
  dělá týž průchod bez dětského procesu; vrací řádek `entries / applied /
  already / skipped / failed / lastError`, `-1` = žádný verdikt → C# ponechá
  nástroj. `failed` napodobuje `/I`, `skipped` počítá uzly spojení.
- Parita našla dvě skutečné chyby: sizing dotaz provedl mutaci dvakrát a
  podruhé lhal `applied=0` (proto pevná kapacita řádku před prvním openem,
  sizing mód export mutací nemá), a native zkomprimoval uzel spojení, který
  `compact` nikdy nesáhne. Dále změřeno: `FSCTL_GET_COMPRESSION` je
  `0x0009C03C` (ne 639044 = chyba 5); `SET` vyžaduje `GENERIC_ALL`,
  fallback `MAXIMUM_ALLOWED`, kdežto `GET` si vystačí s `GENERIC_READ`.
- Sonda `devtools/probe-ntfs-compression-native.ps1`, dvojčecí stromy po 421
  položkách: **0 nevysvětlených rozdílů**, 2 oznámené odchýleniny při délce
  cesty 260/269 (compact tam přestane), uzel spojení 0/0 a jeho cíl 2/2, ReadOnly 2081/2081,
  zrušení `-1` se 21 navštívenými a 0 změněnými stavy, pět odmítnutých kořenů
  `-1`, idempotence `applied=0 already=420 skipped=1`. Čas 1,32× a 1,51×
  komprimace, 1,18× a 1,17× dekomprimace, o jeden proces méně.
- Crate 13.9.0, runtime ABI `0x000D3200` (`NtfsCompressionAbi`), jádro
  `EDEF32017FEAF9E37991104698B577BFD74311A4504B238D576189CE03C7E685`, 676 352 B.
  `rustfmt --check` čistý, `clippy` bez varování, CoreTests 116/116,
  QualityTests 43/43.
- Vydáno a nainstalováno jako **17.87.0** (commit `fc57413`): brána 149,03 s,
  instalátor SHA `0088C1A5…40A92D`, EXE i RuntimeHost `17.87.0.0`, HKLM
  `17.87.0`, jádro v Program Files shodné se `src/.../Native`.

## Dávky 72-83 (17.76.0-17.86.0) – zkráceně

- 83 / 17.86.0 (`2cf21fa`): mazání kanálů bylo jeden `wevtutil cl` na kanál,
  nyní jediné `EvtClearLog(None, channel, NULL, 0)`; `-1` = neodpověděl →
  fallback, nikdy se nepočítá jako vymazané. 317 prázdných kanálů, 0 rozdílů
  ve verdiktu, 315/315 stejný kód 5, 150 ms proti 4 181 ms = 27,94×.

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
