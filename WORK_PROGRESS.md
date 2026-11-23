## 17.94.0 - 23. 11. 2026, Dávka 91: Rozhodnutí nad textem nástroje počítá jádro (vydáno jako 17.93.0)

- Pět otázek položených textu, který už volající drží v ruce, je v jádře
  (`tool_output.rs`): `bcdedit` `hypervisorlaunchtype Off`
  (`CatalogService` tweak `sys.hypervisor`), BCD override časování
  (`disabledynamictick` / `useplatformclock`), stav přechodových rozhraní IPv6
  z `netsh` (repair diagnostics), label architektury CPU z názvu procesoru
  (`PerformanceProfilesService.DetectCpuArchitecture`) a identifikátory souborů
  na Googlu ze stránky (`GpuDriverService`). Managed `Regex` zůstává fallback,
  ochranné read-back (`/deletevalue`, `whoami`) zůstávají managed.
- Jádro buď odpoví totéž co `Regex`, nebo se odmlčí (`-1`): osamocený `CR`,
  U+0085, U+2028, U+2029 (kotvy jsme neměřili), jednotky, kde se horní a dolní
  model rozcházejí (`İ`, `ı`, `ſ`, kelvinské `K`, surrogáty), číslice mimo ASCII
  (~725 jednotek) a vnořená NUL. Český `netsh` text (`Zakázáno`, `Vypnuto`)
  odmlčení nepotřebuje – pokrývá ho jednotkový fold, což z-portu dělá pokrytí
  i na českém stroji.
- Parita `devtools/probe-tool-output-native.ps1`: 15 vyčerpávajících auditů po
  všech UTF-16 jednotkách (65 535 na audit) = **948 597 srovnání, 0 rozdílů**,
  plus 166 výrobních tvarů (29 verdiktů + 137 textů), odmítnutí jen u
  surrogátových vzorků. Brána 144,45 s (24/24 + 43/43) a 92/92 power-plan
  regrese cíleně, žádné tvrzení o zrychlení – přínosem je pokrytí.
- Vydáno a nainstalováno jako **17.93.0** (commit `8ee5461`): instalátor SHA
  `A503F54A1592E41E0BE0D4287D9683A3DC6232A7C9A9340545340A4BD83380C6`, EXE
  `17.93.0.0`, HKLM `17.93.0`, Source `17.94.0`. Crate 13.13.0, ABI
  `0x000D3600` s jednou bránou `ToolOutputVerdictAbi` pro pět exportů, DLL
  `D715A792973E656FE1162931A481A031702D69471AB0CA4DE3EF7C4F4CA910A7` / 708 096 B
  i v Program Files. Debloater: `drivers` a `repair-scan` čekají na v-process
  náhradu tvrdého zabití; reálný čas otevření dluží uživatel. Živý plán ani
  registry ne, čtyři hodnoty `Never` beze změny.

## Dávky 72-90 (17.76.0-17.92.0) – zkráceně

Detaily, čítače a nástrahy jsou v project auto-memory a v CHANGELOGu.

- 90 / 17.92.0 (`dc3773c`): popisek AC hodnoty plánu, popisek politiky
  přerušení, skupina zařízení interrupt listu a kodér fixní tabulky `winget
  upgrade` (`upgrade_table.rs`) v jádře; 714 id × hodnota, 14 politik, 29
  dvojic class/name, 35 textů tabulky, 322 řádků, 0 rozdílů. Crate 13.12.0,
  ABI `0x000D3500`. `bounded_utf16_or_empty` dlužil null odpověď své
  dokumentaci – sonda to odhalila, limit class/name 4 095/65 535.
- 89 / 17.91.0 (`d9b6893`): skupina řádku inventury ovladačů (11. sloupec) a
  skupina balíčku Debloateru v jádře; 202/202 a 179/179, oboje pod rozlišením
  sondy. Crate 13.11.0, ABI `0x000D3400`.
- 88 / 17.90.0 (`cbbdd7a`): detail Debloateru nepočítá druhá kopice aplikace –
  akce `apps` není v `PrivilegedActions`, dětský proces jen zdědil token a
  345–374 ms (62 % pasu) byla režie launche.
- 86 / 17.89.0 (`28508e2`): `FindPackage(fullName)` / `FindPackageForUser`
  místo dvojího vyjmenování; 398 identit, 0 rozdílů, 45,9 → 0,30 ms.
- 85 / 17.88.0 (`857c0aa`): `spanky_get_power_alias_rows_utf8` místo
  `powercfg /aliases`; 33/33, 58,8 ms proti 7,58 µs.
- 84 / 17.87.0 (`fc57413`): `spanky_set_ntfs_compression` místo `compact`;
  421/421, 1,32-1,51×; mutace nemá sizing mód.
- 83 / 17.86.0 (`2cf21fa`): `EvtClearLog` místo `wevtutil cl`; 317 kanálů,
  27,94×.
- 82 / 17.85.0 (`af030b8`): `spanky_resolve_indirect_string_utf8` rozbaluje
  `DisplayName`; 59/81 přijato, ABI `0x000D3000`.
- 72-80 / 17.76.0-17.84.0: úklid diagnostiky (45 markerů, 147,4 MB; commit
  `9435015` bez vydání), bílé bliknutí při otevírání/zavírání (`hbrBackground`
  třídy `Win32Window`), zbylí read kandidáti uzavřeni měřením, DF test bez
  `ping.exe` (6,2 s → 0), memoizace `DebloatSearch.Normalize` (0,49 ms +
  235 543 B → 0,07-0,09 ms na kláves), IPv4 zápis MTU (`642d200`), brána
  seedne Core (`MSB3030` pryč, `RELEASE_HOST_PUBLISH_MS 3966 → 846`),
  `PlanLogos` bez dvojího WinRT čtení (275 → 191 ms studený), kořen balíčku z
  `PackageRootFolder` (79/81, 81/81 ikon).

## Still open

- Kodek davka (92): `CleanPowerShellMessage` potřebuje tabulku HTML entit
  (`WebUtility.HtmlDecode`), `DnsResolverCatalogService.ParseUpstreamSource`
  sémantiku `Uri.TryCreate`/`uri.Port` a `ExecutableOf`
  `Environment.ExpandEnvironmentVariables`; u JSON/admise deníků je povinný
  předpoklad ruční strict JSON reader – crate `serde_json` nemá.
- `drivers` a `repair-scan` čtou ve zděděném toku – ušetřily by ~350 ms, ale
  přišly by o tvrdé zabití child procesu (45 s, resp. 2 min). Nejdřív musí
  existovat v-process náhrada toho zabití.
- Read strana je měřeně uzavřená: 68, 69, 71, 75, 76, 80, 81, 82, 84-88. V miss
  pasáži inventáře zbývá ~209 ms: `PublisherDisplayName` (3 ms, mimo registr),
  21 resource-map fallbacků a psaní na disk (1-5 ms).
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
- Žádná nová diagnostická UI; dávky 76-91 mění jen rozhodovací, čtecí,
  sestavovací nebo mazací cestu.
