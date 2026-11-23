## 17.97.0 - 24. 11. 2026, Dávka 94: Rádek 8.3 jmen hlási závěr, který vyřešil fsutil (vydáno jako 17.96.0)

- Řádek `NTFS 8.3 names` bral číslici „volume state is: N“ a popsal ji škálou
  systémové politiky – na C: (svazek 0, politika 1) hlásil „Enabled on all
  volumes“, kde `fsutil` dovozuje `DISABLED`. Teď čte kotvenou souhrnnou větu
  `Based on the above settings, 8dot3 name creation is …`; bez věty je výsledek
  `Nezjištěno`, tedy i při `Error 5` nebo zkráceném výstupu.
- Dvě zbylá pravidla pro číslice (stav svazku, `8dot3name`) jsem odebral z
  jádra, protože po opravené větě je nikdo nevolá. ABI `0x000D3800` beze změny:
  starý volající dostane `-1` a zůstane u managed vzoru. Crate `13.16.0`.
- Měřeno, proč u tohoto zjištění zůstává proces: elevated probe našel v
  `MountedDevices` jen hodnoty, pod `\DosDevices\C:` žádný podklíč, a politika
  `NtfsDisable8dot3NameCreation` je v `Control\Filesystem` jedna pro celý
  systém. Teplé čtení `fsutil` 12 ms, studené 344 ms.
- Sonda po zkrácení na dvě pravidla: 815 888 srovnání, 0 rozdílů, 36 102
  odmlčení (0 v ASCII), `retiredRules=2 stillAnswering=0`. Smoke značka
  `… eight=verdict-only …`, proběhlo `--drift-watchdog-smoke` s exit 0.
- Vydáno a nainstalováno: brána 132,89 s, instalátor SHA
  `412C997AA80188A66C56FBFDB8C6AC4269C73F0027FE263EB71C1C6C804C8224`, EXE i
  RuntimeHost `17.96.0.0`, HKLM `17.96.0`, DLL
  `49A329B595CE4CB7DE87DAF2A70C4FE5262B3F18528B8DD41BCECDEC80ED0D1B` / 733 184 B,
  commit `cdce16d`, Source `17.97.0`. CoreTests 116/116, QualityTests 43/43,
  Rust 62/62, clippy čistý.
- Debloater: `drivers` a `repair-scan` čekají na v-process náhradu tvrdého
  zabití; reálný čas otevření dluží uživatel. Živý plán ani registry ne, čtyři
  hodnoty `Never` beze změny.

## Dávky 72-93 (17.76.0-17.95.0) – zkráceně

Detaily, čítače a nástrahy jsou v project auto-memory a v CHANGELOGu.

- 93 / 17.95.0 (`be708cc`, `d3c1bde`, `9273710`): pět textových otázek nad
  řetězcem, který už volající drží, přešlo do `tool_output.rs`; hranici slova
  hlídá `word_class_table.rs` s oraclem `[regex]'\b='` (liší se `U+200C`/
  `U+200D` oproti `\w`). 941 418 srovnání, 0 rozdílů, devět běhů 0,29–1,70× =
  nic se nezrychlilo, port jen pokrytí. Crate 13.15.0, ABI `0x000D3800`.

- 92 / 17.94.0 (`5cad921`): tři kodeky místo vzorce na místě volání – CLIXML
  zpráva s kompletním `HtmlDecode` (253 entit z běhové tabulky runtime), třída
  znaku pro název cache balíčku, přímý spouštěč hodnoty `Run`; 1 332 004
  srovnání, 0 rozdílů; zpráva 1,89×, spouštěcí příkaz 4,85×; dvě čtení fóra
  zůstala managed (0,02× na 63 KB). Crate 13.14.0, ABI `0x000D3700`.
- 91 / 17.93.0 (`8ee5461`): pět otázek nad textem nástroje (`tool_output.rs`) –
  `bcdedit` hypervisor, BCD časování, stav přechodových rozhraní IPv6, label
  architektury CPU, identifikátory souborů na Googlu; 948 597 srovnání, 0
  rozdílů; přínosem je pokrytí (český `netsh` text), ne čas. Crate 13.13.0,
  ABI `0x000D3600`.
- 82-90 / 17.85.0-17.92.0 (`af030b8`, `2cf21fa`, `fc57413`, `857c0aa`,
  `28508e2`, `cbbdd7a`, `d9b6893`, `dc3773c`): rozbalení `DisplayName`,
  cílový dotaz na identitu balíčku místo dvojího vyjmenování (398 identit,
  45,9 → 0,30 ms), `powercfg /aliases` (33/33, 58,8 ms → 7,58 µs), `compact`
  (421/421), `wevtutil cl` (317 kanálů, 27,94×), detail Debloateru bez druhé
  kopice aplikace (345–374 ms byla režie launche), skupina inventury ovladačů
  a skupina balíčku, popisky AC hodnoty / politiky přerušení / třídy zařízení
  a kodér tabulky `winget upgrade` (714 id, 14 politik, 322 řádků, 0 rozdílů).
  Crate 13.11.0-13.12.0, ABI `0x000D3400`-`0x000D3500`.
- 72-80 / 17.76.0-17.84.0: úklid diagnostiky (45 markerů, 147,4 MB; commit
  `9435015` bez vydání), bílé bliknutí při otevírání/zavírání (`hbrBackground`
  třídy `Win32Window`), zbylí read kandidáti uzavřeni měřením, DF test bez
  `ping.exe` (6,2 s → 0), memoizace `DebloatSearch.Normalize` (0,49 ms +
  235 543 B → 0,07-0,09 ms na kláves), IPv4 zápis MTU (`642d200`), brána
  seedne Core (`MSB3030` pryč, `RELEASE_HOST_PUBLISH_MS 3966 → 846`),
  `PlanLogos` bez dvojího WinRT čtení (275 → 191 ms studený), kořen balíčku z
  `PackageRootFolder` (79/81, 81/81 ikon).

## Still open

- Co z textu zbývá: `DnsResolverCatalogService.ParseUpstreamSource` (sémantika
  `Uri.TryCreate`/`uri.Port`), `GTweakLocalScriptService` sken `https?://…` a
  JSON/admise deníky – tam je povinný předpoklad ruční strict JSON reader, crate
  `serde_json` nemá. U všech tří nejdřív ověřit zákon davky 92/93: pravidlo nad
  stringem v paměti nezrychlí, port se vyplatí jen tam, kde nahradí spuštění
  procesu.
- `drivers` a `repair-scan` čtou ve zděděném toku – ušetřily by ~350 ms, ale
  přišly by o tvrdé zabití child procesu (45 s, resp. 2 min). Nejdřív musí
  existovat v-process náhrada toho zabití.
- Read strana je měřeně uzavřená: 68, 69, 71, 75, 76, 80, 81, 82, 84-88, 92-93.
  V miss pasáži inventáře zbývá ~209 ms: `PublisherDisplayName` (3 ms, mimo
  registr), 21 resource-map fallbacků a psaní na disk (1-5 ms).
- Zbylé nástroje jsou produkt nebo bezpečnostní brána: `winget` (struktura jen
  v jeho COM API), `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` guard před extrakcí
  ovladačů, `whoami /groups` ověření tokenu, `GTweakLocalScriptService`
  spouští skripty uživatele. Registry mutace zůstávají na trvanlivém zápisu
  (6,7 µs zápis proti 1 550 µs zápis souboru).
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  spuštěná nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API; worker slouží jen k mutacím a
  streamovaným akcím. Strážné brány, čtecí cesty i ochranná omezení beze změny.
- Produkční `debloat.log` nerozliší ~10 ms na inventurním pasu (rozptyl
  41-53 ms); měřitelná dávka musí počítat s řádovým efektem nebo sondou.
- Vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel, stejně jako
  reálný čas otevření Debloateru.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91×,
  `CrashDumpService` bez retenčního okna.
- Žádná nová diagnostická UI; dávky 76-93 mění jen rozhodovací, čtecí,
  sestavovací nebo mazací cestu.
