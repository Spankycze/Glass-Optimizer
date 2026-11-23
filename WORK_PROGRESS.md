## 17.92.0 - 23. 11. 2026, Dávka 89: Skupina řádku se počítá v jádře (vydáno jako 17.91.0)

- Skupina ovladačů se odvozovala z `class + " " + name` v další managed passi
  nad řádky, které jádro právě sestavilo; nově jede jako 11. sloupec a
  `DriverInventoryService.Classify` je pryč. Skupinu balíčku Debloateru počítá
  ze samostatného názvu balíčku jádro (`spanky_classify_installed_app`);
  parametr `publisher` se v pravidle nikdy nečetl, proto zmizel.
- Fold je jednosignální horní mapa, tedy totéž co ordinal-ignore-case. Znaky s
  vícesignálovou horní mapou (`ß`, ligatury) se nerozšiřují, aby needle
  nikdy nevznikl pouze expanzí.
- Parita: 202/202 řádků ovladačů (2 s prázdným názvem běžely nad id, 137 s
  diakritikou), 179/179 názvů balíčku (172 reálných + 7 hraničních) a jeden
  prázdný název bez verdiktu, kde managed pravidlo odpoví stejně.
- Žádné tvrzení o zrychlení: 0,40 µs foldu na řádek (~80 µs inventura), pass
  nad 179 názvy 0,48 ms native proti 0,59 ms managed – oboje pod rozlišením
  sondy. Přínosem je pokrytí Rustu, ne výkon.
- Vydáno a nainstalováno jako **17.91.0** (commit `d9b6893`): brána 140,87 s,
  instalátor SHA `4F50DB71…1F1D83`, EXE i RuntimeHost `17.91.0.0`, HKLM
  `17.91.0`, Source `17.92.0`, 24/24 + 92/92 + 43/43. Crate 13.11.0, ABI
  `0x000D3400`, DLL `627D87BF…2512ADF` / 684 032 B i v Program Files. Debloater: `drivers` a `repair-scan`
  čekají na v-process náhradu tvrdého zabití při timeoutu; reálný čas
  otevření dluží uživatel. Živý plán ani registry ne, žádná živá odinstalace,
  čtyři hodnoty `Never` beze změny.

## Dávky 72-88 (17.76.0-17.90.0) – zkráceně

Detaily, čítače a nástrahy jsou v project auto-memory a v CHANGELOGu.

- 88 / 17.90.0 (`cbbdd7a`): detail Debloateru se nepočítá ve druhé kopii
  aplikace – akce `apps` není v `PrivilegedActions`, takže dětský proces jen
  zdědil token a 345–374 ms (62 % pasu) byla režie launche. Nenucený detail
  jde přes čerstvý souhrn + trvalá mapa ikon, `GetViaWorkerAsync` pryč.

- 86 / 17.89.0 (`28508e2`): `FindPackage(fullName)` / `FindPackageForUser`
  místo dvojího vyjmenování všech balíčků všech uživatelů; parita 398
  identit, 0 rozdílů, 45,9 → 0,30 ms (154×). AppModel Repository
  registraci nenahradí (19 resource balíčků bez klíče); read cesta
  zůstává managed (nativní point-read 0,56×), žádné ABI.

- 85 / 17.88.0 (`857c0aa`): `spanky_get_power_alias_rows_utf8` místo
  `powercfg /aliases` – 33 řádků `SYMBOL\tguid`, 58,8 ms proti 7,58 µs =
  7 757×, parita 33/33, token→GUID 15/15, sizing `-1621`.
- 84 / 17.87.0 (`fc57413`): `spanky_set_ntfs_compression` místo
  `compact /C|/U`; parita 421/421, 1,32-1,51×; mutace nemá sizing mód.
- 83 / 17.86.0 (`2cf21fa`): `EvtClearLog` místo `wevtutil cl`; 317 kanálů,
  0 rozdílů, 150 ms proti 4 181 ms = 27,94×.
- 82 / 17.85.0 (`af030b8`): `spanky_resolve_indirect_string_utf8` rozbaluje
  `DisplayName`; 59/81 přijato, 131 → 45 ms studený, ABI `0x000D3000`.
- 81 / 17.84.0 (`fb0bab9`): kořen balíčku z `PackageRootFolder`; 79/81 kořenů,
  81/81 ikon, miss pasáž 249 → 209 ms.
- 80 / 17.83.0 (`a2559f4`): `PlanLogos` bez dvojího čtení; 275 → 191 ms
  studený, alokace 495 096 → 338 128 B.
- 79 / 17.82.0 (`64e2116`): brána seedne Core → `MSB3030` pryč,
  `RELEASE_HOST_PUBLISH_MS 3966 → 846`.
- 78 / 17.81.0 (`642d200`): IPv4 zápis MTU (legacy `SitePrefixLength=64`,
  chyba 87) – při AF_INET se posílá nula.
- 77 / 17.80.0: memoizace `DebloatSearch.Normalize`, 0,49 ms + 235 543 B na
  kláves → 0,07-0,09 ms; přes FFI by se jen kopírovaly texty.
- 76 / 17.79.0: DF test bez `ping.exe` (6,2 s → 0; 1 026 → 4 ms).
- 72-75 / 17.76.0-17.78.0: úklid diagnostiky (45 markerů, 147,4 MB), bílé
  bliknutí při otevírání/zavírání (`hbrBackground` třídy `Win32Window`),
  zbylí read kandidáti uzavřeni měřením.

## Still open

- Produkční `debloat.log` nerozliší ~10 ms na inventurním pasu (rozptyl
  41-53 ms); měřitelná dávka musí dopředu počítat s řádovým efektem nebo
  kompilovanou sondou.
- Read strana je měřeně uzavřená: 68 zdroj, 69 produkční časy, 71 davkové
  procesy, 75 zbylí kandidáti, 76 nástrojová strana, 80 dvojí čtení, 81 kořen,
  82 název, 86 cílený dotaz i jednodotazová detekce, 87 JSON kodek trvalých
  cache (≤ 7 ms z 62 ms pasu), 88 proces navíc u detailní inventury. V miss
  pasáži inventáře zbývá ~209 ms: `PublisherDisplayName` (3 ms, mimo registr),
  21 resource-map fallbacků a psaní na disk (1-5 ms).
- Zbylé nástroje jsou produkt nebo bezpečnostní brána: `winget` (struktura jen
  v jeho COM API), `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` guard před extrakcí
  ovladačů, `whoami /groups` ověření tokenu, `GTweakLocalScriptService`
  spouští skripty uživatele. Jejich mutace se nedají
  dokázat bez živého zásahu, který pravidla zakazují; registry mutace zůstávají
  na trvanlivém zápisu (6,7 µs zápis proti 1 550 µs zápis souboru).
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  v `finally` spuštěna nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API; worker mu teď slouží jen k mutacím a
  streamovaným akcím. Strážné brány, čtecí cesty i ochranná omezení se nemění,
  žádné živé odinstalace.
- `drivers` a `repair-scan` čte ve zděděném toku – ušetřily by ~350 ms, ale
  přišly by o tvrdé zabití child procesu (45 s, resp. 2 min). Nejdřív musí
  existovat v-process náhrada toho zabití, jinak změnu nedělám.
- Vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel, stejně jako
  reálný čas otevření Debloateru po instalaci 17.90.0.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91×,
  `CrashDumpService` bez retenčního okna. `Missing --worker-out` byla jedna
  smyčka z 2026-11-22 (30×, vnější volání bez parametru), od té doby nikdy.
- Žádná nová diagnostická UI; dávky 76-88 mění jen rozhodovací, čtecí,
  sestavovací nebo mazací cestu.
