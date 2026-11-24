## 17.101.0 - 24. 11. 2026, Dávka 98 (vydáno jako 17.100.0): Bezpečnostní brána privileged spouštění odpovídá z jádra

- `PrivilegedProcessRunner` je brána toho, co smí aplikace spustit s právy; obě
  rozhodování (`IsAllowedExecutable`, `IsAllowedArguments`) teď počítá
  `privileged_gate.rs` (731 ř., 10 testů) za exporty
  `spanky_privileged_executable_allowed` a `spanky_privileged_arguments_allowed`.
- Verdikt je trojhodnotový: `1` povoleno, `0` jistě zamítnuto, `-1` bez verdiktu
  a teprve za `-1` platí nedotčená managed pravidla jako fallback. Jádro samo
  odpovědět odmítne při CR/LF/NUL v hrubých argumentech, u neprokazatelného
  skládání a u ne-ASCII názvu spouštěče.
- Parita 86/86 s 0 rozdíly (43 povoleno / 43 zamítnuto) nad vstupy ze 23 reálných
  volacích míst; sonda zvlášť počítá FFI dotazy answered/declined (85/1), aby
  nemohla projít na čistém fallbacku. Z kontroly chování: `switch` po
  `ToLowerInvariant` srovnává ordinálně (jádro nesmí skládat podruhé),
  `int.TryParse` na U+00A0 a číslici selhává, regex `$` dovoluje koncový LF.
- Není to zrychlení, tvrdíme pokrytí: 0,110 ms proti 0,071 ms na řádek = 0,64×,
  ~0,5 µs navíc před spuštěním procesu, který stojí milisekundy.
- Nález mimo port: argument resetu DHCP (`dnsclient set dnsserver … index=`)
  současná schválená smlouva zamítá; při portu se chování měnit nesmí, jen je
  zaznamenané a čeká na rozhodnutí zadavatele.
- Crate `13.19.0`, ABI `0x000D3B00`, DLL
  `FFF8D7FF1ADABF4A26DDD5E77FB3510ECB0551CD0B1C6FBC3329E47E14E8F7AA` / 760 320 B.
  Vzhled ani UI se nezměnily.

## Dávky 72-97 (17.76.0-17.99.0) – zkráceně

Detaily, čítače a nástrahy jsou v CHANGELOGu a ve sdílené poznámce AI Memory.

- 97 / 17.99.0 (`789ffe9`): katalog upstream resolverů se skládá v jádře
  (`dns_upstream.rs`, `spanky_parse_dns_upstream_utf8`) – 4 searche nad cizím
  textem, parita 0 rozdílů nad živým dokumentem 62 188 B (226 vstupů odpovědělo
  jádro, 3 záměrně bez verdiktu), sken 1,51× ale celek přes FFI rozdíl
  spotřebuje, takže jen pokrytí. `Uri.TryCreate` ořízne okraje, bere `\\` jako
  `/` a prázdný port = výchozí port schématu; klíč se składa po znacích, aby
  sklonění nemohlo prodloužit řetězec. Crate `13.18.0`, ABI `0x000D3A00`.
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
  dovozuje `fsutil`; teď čte kotvenou souhrnnou větu. Proces zůstává: politika
  je jeden DWORD v `Control\Filesystem` (12 ms teplé / 344 ms studené).
- 91-93 / 17.93.0-17.95.0 (`8ee5461`, `be708cc`, `5cad921`, `9273710`): třináct
  otázek nad textem nástroje, který už volající drží (`bcdedit` hypervisor, BCD
  časování, přechodová IPv6, label CPU, identifikátory na Googlu), tři kodeky v
  `clixml.rs` (plné `HtmlDecode`, 253 entit) a hranici slova hlídá
  `word_class_table.rs` (oracle `[regex]'\b='`; `U+200C`/`U+200D` se liší oproti
  `\w`). 941 418 + 1 332 004 + 948 597 srovnání, 0 rozdílů = nic se
  nezrychlilo. Zákon: pravidlo nad stringem v paměti nezrychlí, jen tam, kde
  nahradí launch procesu. Crate 13.13.0-13.15.0, ABI `0x000D3800`.
- 82-90 / 17.85.0-17.92.0 (`af030b8`…`dc3773c`): rozbalení `DisplayName`, cílový
  dotaz na identitu balíčku (398 identit, 45,9 → 0,30 ms), `powercfg /aliases`
  (33/33, 58,8 ms → 7,58 µs), `compact` (421/421), `wevtutil cl` (317 kanálů,
  27,94×), detail Debloateru bez druhé kopie aplikace, skupiny inventur, popisky
  a kodér tabulky `winget upgrade` (714 id, 0 rozdílů). Crate 13.11.0-13.12.0.
- 72-80 / 17.76.0-17.84.0: úklid diagnostiky (45 markerů, 147,4 MB), bílé
  bliknutí při otevírání/zavírání (`hbrBackground` třídy `Win32Window`), read
  kandidáti uzavřeni měřením, DF test bez `ping.exe` (6,2 s → 0), memoizace
  `DebloatSearch.Normalize`, IPv4 zápis MTU (`642d200`), brána seedne Core
  (`RELEASE_HOST_PUBLISH_MS 3966 → 846`), `PlanLogos` bez dvojího WinRT čtení
  (275 → 191 ms), kořen balíčku z `PackageRootFolder` (81/81 ikon).

## Still open

- Co z textu zbývá: `GTweakLocalScriptService` sken `https?://…` a JSON/admise
  deníky – tam je povinný předpoklad ruční strict JSON reader, crate
  `serde_json` nemá. Kandidáti na port se řídí zákonem z dávek 93 a 98: vyplatí
  se jen launch procesu nahradit, nebo fail-closed hranice, kde má rozhodnutí
  lezet za FFI; samotné zrychlení textového pravidla není důvod.
- Tabulka `WindowsDefaultGuardService` (8 skupin, 11 pravidel, odvozené
  `NeedsAdministrator`) je data, ne text – navržená v davce 97 S3, dosud nedělána.
- „Proces na položku" zbývá už jen `defrag /A` (zamítnuto měřením: na 26300
  chybí `defragapi.dll`). Inventura 175 launchů je jinak fallbacky a
  mutacemi; read strana workeru je proměřená a uzavřená, další dávky jsou na
  rozhodovací, mutační a textové straně, ne na straně čtení.
- Zbylé nástroje jsou produkt nebo bezpečnostní brána: `winget` (struktura jen
  v jeho COM API), `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` guard před extrakcí
  ovladačů, `whoami /groups` ověření tokenu, `GTweakLocalScriptService`
  spouští skripty uživatele. U privilegovaných startů už rozhoduje brána v jádře
  (dávka 98), samo spuštění zůstává proces. Registry mutace zůstávají na
  trvanlivém zápisu.
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  spuštěná nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API a je poslední; reálný čas otevření
  a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Pokrytí (ne rychlost), přeříkáno po davce 98: C# 162 838 ř. (`src/**/*.cs`
  bez `obj`/`bin`), z toho `MainWindow*.cs` 46 969 = vzhled a `Services/`
  108 103; Rust 28 003 ř. (`native/**/src/*.rs` bez `target`) a 355 unikátních
  `#[no_mangle] extern "C" fn` exportů.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91×,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
