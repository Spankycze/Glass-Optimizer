## 17.95.0 - 23. 11. 2026, Dávka 92: Kodek textu, který už volající drží, počítá jádro (vydáno jako 17.94.0)

- Tři kodeky namísto vzorců kompilovaných na místě volání: CLIXML zpráva
  (`PowerShellCenterService.CleanPowerShellMessage`), třída znaku pro název
  cache balíčku (`GpuDriverService.TrySanitizeSource`) a přímý spouštěcí soubor
  hodnoty `Run` (`StartupManagerService.ExecutableOf`, nové `startup_command.rs`
  s reálnou `ExpandEnvironmentStringsW`). Managed `Regex` zůstává fallback.
- `clixml.rs` obsahuje kompletní `WebUtility.HtmlDecode`: 253 pojmenovaných entit
  převzatých z běhové tabulky runtime (`HtmlEntities.s_lookupTable`), numerická
  těla obou zápisů, neznámá entita se vrací jako text. Read-back a ochranná
  pravidla zůstávají v managed volajících.
- Parita `devtools/probe-message-codecs-native.ps1`: 22 auditů po 65 535
  jednotkách + 253 entit + 57 924 číselných těl = **1 332 004 srovnání,
  0 rozdílů**. Odmlčení jen ve čtyřech třídách: surrogáty, `İ`/`ı`/`ſ`/`K`,
  číslice mimo ASCII, vnořená NUL (tu odmlčuje i facade) a tělo, které managed
  ořízne nebo podepíše.
- Měřeno i časem: zpráva 49,09 → 25,92 µs (1,89×), spouštěcí příkaz 9,50 →
  1,96 µs (4,85×), název zdroje 0,52 → 0,58 µs a 63 KB zpráva 727 → 1 031 µs,
  oboje srovnatelné. Dvě čtení fóra s uvolněním ovladače (verze z titulku a
  `href`) zůstala managed a bez exportu: na 63 KB vstupu 11,79 proti 612,21 µs
  (0,02×) – sken po jednotkách nepřekoná SIMD prefix kompilovaného regexu a ani
  samotná ABI hranice tam nedá víc než řádově 0,16×.
- `fold_unit` má rychloucestu pro ASCII (0x61-0x7A o 0x20), což zlevňuje každý
  ignore-case sken; identitu potvrdily audity. Crate 13.14.0, feature
  `Win32_System_Environment`, ABI `0x000D3700`, DLL vydané 17.94.0
  `E44F2BDFF3B8CC4575266DB90A84DE9227342D84C1EB2844DD45F24A1FDCBF92` / 720 384 B
  (místní rebuild před commitem měly jiný hash – build jádra není
  byte-reprodukovatelný). Vydáno a nainstalováno: brána 149,50 s, instalátor
  SHA `627D6E4360BD94D7E31F2930C6C8FF156271D191D793B748D1351877D2971150`,
  EXE i RuntimeHost `17.94.0.0`, HKLM `17.94.0`, commit `5cad921`, Source
  `17.95.0`.
  Debloater: `drivers` a `repair-scan` čekají na v-process náhradu tvrdého
  zabití; reálný čas otevření dluží uživatel. Živý plán ani registry ne, čtyři
  hodnoty `Never` beze změny.

## Dávky 72-91 (17.76.0-17.93.0) – zkráceně

Detaily, čítače a nástrahy jsou v project auto-memory a v CHANGELOGu.

- 91 / 17.93.0 (`8ee5461`): pět otázek nad textem nástroje (`tool_output.rs`) –
  `bcdedit` hypervisor, BCD override časování, stav přechodových rozhraní IPv6,
  label architektury CPU, identifikátory souborů na Googlu; 15 auditů = 948 597
  srovnání, 0 rozdílů; přínosem je pokrytí (český `netsh` text), ne čas. Crate
  13.13.0, ABI `0x000D3600`, instalátor SHA `A503F54A…80C6`.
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

- Co z textových kodeků zbývá: `DnsResolverCatalogService.ParseUpstreamSource`
  (sémantika `Uri.TryCreate`/`uri.Port`), místa se třídou `\b` (zatím neměřená
  Unicode word class) a JSON/admise deníky – tam je povinný předpoklad ruční
  strict JSON reader, crate `serde_json` nemá.
- `drivers` a `repair-scan` čtou ve zděděném toku – ušetřily by ~350 ms, ale
  přišly by o tvrdé zabití child procesu (45 s, resp. 2 min). Nejdřív musí
  existovat v-process náhrada toho zabití.
- Read strana je měřeně uzavřená: 68, 69, 71, 75, 76, 80, 81, 82, 84-88, 92.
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
- Žádná nová diagnostická UI; dávky 76-92 mění jen rozhodovací, čtecí,
  sestavovací nebo mazací cestu.
