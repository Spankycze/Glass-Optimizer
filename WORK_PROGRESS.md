## 17.96.0 - 23. 11. 2026, Dávka 93: Hranice slova má tabulku z běhu, zbylá textová pravidla počítá jádro (vydáno jako 17.95.0)

- Pět otázek nad textem, který už volající drží v ruce, přešlo do
  `tool_output.rs`: číslice `NTFS DisableDeleteNotify` (`\b` na obou koncích),
  číslice `DisableLastAccess`, číslice stavu svazku a stavu `8dot3name` z výstupu
  `fsutil` (`StorageOptimizationService`) a tři pole argumentu
  `/setacvalueindex`, který si aplikace psala sama (`PerformanceProfilesService`).
  Managed `Regex` zůstává fallback, `int.TryParse` zůstává u volajícího.
- Pravidlo `TRIM` vytáhlo do jádra tabulku třídy znaku `word_class_table.rs`
  (8 192 B), kterou generuje `devtools/generate-word-class-table.ps1`. Důležitý
  rozdíl: oracle je samotná hranice `[regex]'\b='`, ne `\w` – přes celou BMP se
  liší právě `U+200C` a `U+200D`, které hranice počítá jako slovo. S tabulkou z
  `\w` padaly 4 rozdíly; hlídá to test
  `the_joiners_are_word_units_although_the_class_is_not`.
- Parita `devtools/probe-tool-captures-native.ps1`: 16 auditů po 62 758
  jednotkách + 88 výrobních tvarů = **941 418 srovnání, 0 rozdílů**. Odmlčení
  41 656, z toho 0 v ASCII (číslice mimo ASCII, nepárové surrogáty, vnořená NUL
  už před přechodem, text přes 1 MB).
- Čas, devět nezávislých měření: poměry 0,29–1,70× a navzájem se liší víc než
  rodiny mezi sebou (`TRIM` 0,58–1,17×, `DisableLastAccess` 0,70–1,70×, stav
  svazku 0,55–1,04×, `8dot3name` 0,40–0,60×, `/setacvalueindex` 0,41–0,59×,
  shodný argument 0,80–1,13×, bez shody 0,29–0,71×).
  **Nic se nezrychlilo** – port je pro pokrytí; absolutní rozdíl 0,1–1,6 µs
  nepozná cesta, která před otázkou platí spuštění nástroje v milisekundách. Na
  20 480 jednotkách prohrává sken 0,01–0,02× a zpevnění řetězce místo kopie
  marshalérem nic nemění (1,9–6,5 % tam i zpět).
- Zavřeno měřením, ne odhadem: pátý kandidát `ModuleVersion` z `.psd1` manifestu
  zůstává managed regex (6,5–7,7× pomalejší – prověřit soubor celý proti vzoru,
  který zastaví na první řádce). Důvod je zaznamenán u `CleanPowerShellMessage`.
- Šetří práci, kterou pravidlo dělá tak jako tak: slité stráže
  `fold_and_digit_are_provable` a jeden buffer pro řádek `/setacvalueindex` místo
  čtyř alokací. Crate `13.15.0`, ABI `0x000D3800` beze změny, DLL
  `DFFDEBF20E26A82D29DF9A1144CF432D6CBD993D134BB639E5C01853D69C5A92` / 733 184 B
  (shodná v `src/.../Native`, Program Files i v committu). 62/62 Rust testů,
  clippy čistý. Vydáno a nainstalováno: brána 137,72 s, instalátor SHA
  `842F2A1FFF38514AD9DA7C8694393700355A5C2BA4790A1A4649B290F427B65C`, EXE
  `17.95.0.0`, HKLM `17.95.0`, commit `be708cc`, Source `17.96.0`.
- Poznámka k poctivosti měření: text CHANGELOGu pro 17.95.0 byl po vydání
  přepsán na pásma z devíti běhů (původní znění mělo jen první běh, který
  podsouvá „1,23×“). Vydaný instalátor nese staré znění; zdroj je přesnější a
  příště se pásma měření publikují až po opakování.
  Debloater: `drivers` a `repair-scan` čekají na v-process náhradu tvrdého
  zabití; reálný čas otevření dluží uživatel. Živý plán ani registry ne, čtyři
  hodnoty `Never` beze změny.

## Dávky 72-92 (17.76.0-17.94.0) – zkráceně

Detaily, čítače a nástrahy jsou v project auto-memory a v CHANGELOGu.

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
