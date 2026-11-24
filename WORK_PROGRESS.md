## 17.100.0 - 24. 11. 2026, Dávka 97 (vydáno jako 17.99.0): DNS katalog upstream se skládá v jádře

- Čtyři searche nad cizím textem (`CreateUdpTcp`/`CreateDoh`/`CreateDot`/`CreateDoq`,
  výchozí porty, HTTPS brána, slučování klíčů) jsou `dns_upstream.rs` a export
  `spanky_parse_dns_upstream_utf8`; služba nejdřív volá jádro a jen bez verdiktu
  staví tabulku sama.
- Měřeno na živém dokumentu (62 188 B, 340 volacích míst): sken 0,344 ms proti
  0,520 ms přes `Regex` = 1,51×, celek přes FFI 0,752 ms. Kódování UTF-8 a
  dekódování řádků rozdíl spotřebují, proto vydáváme pokrytí bez tvrzení o
  zrychlení. Proces se tam nikdy nespouštěl.
- Parita 0 rozdílů: oracle = původní managed builder, kandidát = produkční
  `ParseUpstreamSource` včetně mapování na `DnsResolverDefinition`;
  `RustNativeCore.TryParseDnsUpstream` v sondě říká, které vstupy odpovědělo
  jádro (226), aby sonda neprošla na čistém fallbacku. 3 vstupy bez verdiktu
  záměrně: tab/newline uvnitř uvozovek a prázdný dokument.
- Zjištěno měřením: `Uri.TryCreate` ořízne okraje, bere `\\` jako `/` a prázdný
  port za dvojtečkou = výchozí port schématu; selhání `int.TryParse` nechává
  výchozí port protokolu; `OrdinalIgnoreCase` skládá 1:1, kdežto Rust
  `to_lowercase()` může prodloužit – klíč se proto składa po znacích.
- Disková cesta (`dns-resolvers.json`) zůstává managed: `IsValid`/`Key` sdílí
  s JSON čtením a crate `serde_json` nemá. Crate `13.18.0`, ABI `0x000D3A00`,
  DLL `F33D900620A3C478D6E96BF3A4CAB97D5A2F61CD1D3A5B292BF3D177BFC70F0B` /
  749 056 B. Vzhled ani UI se nezměnily.

## Dávky 72-96 (17.76.0-17.98.0) – zkráceně

Detaily, čítače a nástrahy jsou v project auto-memory a v CHANGELOGu.

- 96 / 17.98.0 (`16806ca`): revalidace aktivního schéma při úklidu duplicit
  přešla z `powercfg /getactivescheme` (20,2 ms) na `PowerGetActiveScheme`
  (0,101 ms) = 200× a jeden launch navíc na kandidáta; parita 20/20 GUID, jen
  delegát `tryRevalidateNative` mění zdroj GUID, verdikt i výjimka zůstávají.
  `defrag /A` zamítnuto sondou: na 26300 chybí `defragapi.dll` a verdikt
  odpovídá službě `defragsvc`.
- 95 / 17.97.0 (`1761121`): inventura ovladačů se čte v tomto procesu – nativní
  průchod SetupAPI 110–160 ms proti 345–374 ms režii spuštění workeru; export
  má `cancel` čtený jednou na zařízení a zrušený průchod odpoví `-1`. Pryč
  čtyři nezapojené read akce workeru a mrtvý `GetStatesLocalSnapshotAsync`.
- 94 / 17.96.0 (`cdce16d`, `ad72090`): rádek `NTFS 8.3 names` popisoval číslici
  „volume state is: N" škálou politiky, takže na C: hlásil opak toho, co
  dovozuje `fsutil`; teď čte kotvenou souhrnnou větu. Proces zůstává, protože
  politika je jeden DWORD v `Control\Filesystem` (12 ms teplé / 344 ms studené).
- 91 / 17.93.0 (`8ee5461`) až 93 / 17.95.0 (`be708cc`, `9273710`): třináct otázek
  nad textem nástroje, který už volající drží (`bcdedit` hypervisor, BCD
  časování, přechodová IPv6, label CPU, identifikátory na Googlu), a tři kodeky
  do `clixml.rs` (CLIXML s kompletním `HtmlDecode`, 253 entit); hranici slova
  hlídá `word_class_table.rs` s oraclem `[regex]'\b='` (liší se
  `U+200C`/`U+200D` oproti `\w`). 941 418 + 1 332 004 + 948 597 srovnání,
  0 rozdílů = nic se nezrychlilo, port jen pokrytí. Zákon zůstává: pravidlo nad
  stringem v paměti nezrychlí, vyplatí se jen tam, kde nahradí launch procesu.
  Crate 13.13.0-13.15.0 (92 / 17.94.0 `5cad921`), ABI `0x000D3800`.
- 82-90 / 17.85.0-17.92.0 (`af030b8`…`dc3773c`): rozbalení `DisplayName`, cílový
  dotaz na identitu balíčku (398 identit, 45,9 → 0,30 ms), `powercfg /aliases`
  (33/33, 58,8 ms → 7,58 µs), `compact` (421/421), `wevtutil cl` (317 kanálů,
  27,94×), detail Debloateru bez druhé kopice aplikace, skupiny inventur,
  popisky a kodér tabulky `winget upgrade` (714 id, 322 řádků, 0 rozdílů).
  Crate 13.11.0-13.12.0.
- 72-80 / 17.76.0-17.84.0: úklid diagnostiky (45 markerů, 147,4 MB), bílé
  bliknutí při otevírání/zavírání (`hbrBackground` třídy `Win32Window`), zbylí
  read kandidáti uzavřeni měřením, DF test bez `ping.exe` (6,2 s → 0), memoizace
  `DebloatSearch.Normalize`, IPv4 zápis MTU (`642d200`), brána seedne Core
  (`RELEASE_HOST_PUBLISH_MS 3966 → 846`), `PlanLogos` bez dvojího WinRT čtení
  (275 → 191 ms), kořen balíčku z `PackageRootFolder` (81/81 ikon).

## Still open

- Co z textu zbývá: `GTweakLocalScriptService` sken `https?://…` a JSON/admise
  deníky – tam je povinný předpoklad ruční strict JSON reader, crate
  `serde_json` nemá. `ParseUpstreamSource` byl poslední kandidát, u kterého se
  vyplatilo jíst režii FFI pro pokrytí cizího vstupu.
- Tabulka `WindowsDefaultGuardService` (8 skupin, 11 pravidel, odvozené
  `NeedsAdministrator`) je data, ne text – davka 97 S3, dosud nedělána.
- Dvě „proces na položku" cesty: revalidace aktivního schématu (dávka 96) a
  `defrag /A` (zamítnuto měřením). Inventura 175 launchů je jinak fallbacky a
  mutacemi; read strana workeru je proměřená a uzavřená, další dávky jsou na
  rozhodovací, mutační a textové straně, ne na straně čtení.
- Zbylé nástroje jsou produkt nebo bezpečnostní brána: `winget` (struktura jen
  v jeho COM API), `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` guard před extrakcí
  ovladačů, `whoami /groups` ověření tokenu, `GTweakLocalScriptService`
  spouští skripty uživatele. Registry mutace zůstávají na trvanlivém zápisu.
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  spuštěná nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API a je poslední; reálný čas otevření
  a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Pokrytí (ne rychlost), nově na změřeném základě: C# 162 790 ř. (`src/**/*.cs`
  bez `obj`/`bin`), z toho `MainWindow*.cs` 46 969 = vzhled a `Services/`
  108 055; Rust 27 237 ř. a 334 unikátních `#[no_mangle]` exportů.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91×,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
