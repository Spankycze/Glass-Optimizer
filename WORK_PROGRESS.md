## 17.89.0 - 23. 11. 2026, Dávka 85: tabulka powercfg aliasů je nativní (vydáno jako 17.88.0)

- `powercfg /aliases` bylo poslední primární čtení přes dětský proces na cestě
  nativních power zápisů – mapa aliasů rozhoduje, zda `PowerReadACValueIndex` /
  `PowerWriteACValueIndex` vůbec dostane GUID. Nový
  `spanky_get_power_alias_rows_utf8` odpoví 33 řádků `SYMBOL\tguid` bez procesu;
  nástroj zůstává fallback pro starší jádro.
- Symboly neexistují v registru (`Control\Power\PowerSettings` má jen GUID klíče
  s lokalizovaným `FriendlyName`), takže jde o přenos tabulky do
  `native/Spanky.NativeCore/src/power_alias.rs`, ne o reimplementaci služby.
- Read-only export má sizing mód: `NULL`/`capacity==0` řekne velikost (1 621 B),
  kapacita pod ní vrací `-1621`. C# parsuje přísně – řádek bez dvou buněk,
  prázdný symbol nebo nerozparsovatelný GUID = žádný verdikt → nástroj,
  protože částečná mapa by tiše snížila počet nativních zápisů.
- Sonda `devtools/probe-power-alias-native.ps1`: **33/33 symbolů, 0 rozdílů,
  0 rozdílů jen ve velikosti písmen**, žádná `MISSING`/`EXTRA`; token→GUID
  15/15 shodných (včetně `SCHEME_CURRENT` a cizího řetězce, zůstávají
  nevyřešené na obou cestách); brána kapacity `-1621` přesně. Čas 58,8 ms
  (průměr z 5) proti 7,58 µs na volání = **7 757×**, o jeden proces méně
  při každém nasazení plánu.
- Crate 13.10.0, runtime ABI `0x000D3300` (`PowerAliasAbi`), jádro
  `FDE8F520B12AEE73A26B35A7F6E4B9FA1AC1833E5CDBEB7FFD247F4BDBF2BEAE`, 680 960 B.
  `rustfmt --check` čistý, `clippy` bez varování, CoreTests 116/116,
  QualityTests 43/43. Čtyři hodnoty `Never` beze změny, živý plán se neměnil.
- Vydáno a nainstalováno jako **17.88.0** (commit `857c0aa`): brána 138,26 s,
  instalátor SHA `CE135E3E…D84D8`, EXE `17.88.0.0`, HKLM `17.88.0`, jádro
  v Program Files shodné se `src/.../Native`.

## Dávky 72-84 (17.76.0-17.87.0) – zkráceně

- 84 / 17.87.0 (`fc57413`): `compact /C|/U /S /I /Q` je jeden
  `FSCTL_SET_COMPRESSION` na položku, nyní `spanky_set_ntfs_compression` s
  řádkem `entries/applied/already/skipped/failed/lastError`; `-1` = žádný
  verdikt, `skipped` počítá uzly spojení. Dvě změřené chyby: sizing dotaz
  u mutací provedl práci dvakrát a podruhé lhal `applied=0` (proto mutace
  sizing mód nemá), native zkomprimoval uzel spojení, kterého se `compact`
  nedotkne. `FSCTL_GET_COMPRESSION` je `0x0009C03C` (639044 = chyba 5).
  Parita 421/421, 0 nevysvětlených rozdílů, 2 oznámené odchýleniny při
  délce cesty 260/269, zrušení `-1` po 21 navštívených / 0 změněných.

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
