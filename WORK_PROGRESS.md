## 17.102.0 - 24. 11. 2026, Dávka 99 (vydáno jako 17.101.0): Rozhodovací tabulka Default Guardu odpovídá z jádra

- `WindowsDefaultGuardService` je jediné místo, které řekne, že nalezená hodnota
  je odchylka od výchozího stavu Windows. Rozhoduje o dvou zásazích – smazat
  nebo přepsat hodnotu pod HKLM, a které skupiny smí worker vzít s právy
  správce. Tabulka 11 pravidel a 8 skupin nyní žije v `default_guard.rs` se
  čtyřmi exporty (`expected_kind`, `restores_by_removing`,
  `needs_administrator`, `should_restore`); verdikt je trojhodnotový a `-1`
  nechává odpovědět nedotčená managed pravidla.
- Parita nad maticí: 4 356 verdiktů (11 pravidel × 9 druhů hodnoty × 44 tvarů
  hodnoty) s 0 rozdíly – 346 vrátit, 3 978 nechat, 32 výjimek vyhodila i stará
  cesta. Dále 88 buněk druhu, 11 dotazů na mazání (6 maže hodnotou) a 13 dotazů
  na skupinu (5 vyžaduje správce). Kopie tabulky v sondě se srovnala pole po
  poli s produkcí, port tedy převzal přesně ta data, která aplikace drží.
- Jádro odpovědělo 624× a pětkrát verdikt odmítlo (skupina mimo tabulku), takže
  fallback zůstal změřený, ne jen zachovaný.
- Nástraha, kterou sonda ukázala: přes hranici leze vykreslený text a číslo
  druhu, nikdy CLR typ. Text `-1` pod druhem DWORD by v jádře vypadal jako
  celočíselná `-1`, na niž se `SvcHostSplitThresholdInKB` vrací. Produkční
  předměstí proto pouští jen dvojice, které registru skutečně vyrobí – absenci,
  text pod STRING a číslo pod DWORD – a všech osm hazardních dvojic sedí na
  staré odpovědi.
- Měřeno 0,102 µs managed proti 0,104 µs na jeden dotaz jádra; sonda kladla
  tři dotazy na řádek, celek 0,33×. Portuje se fail-closed hranice před
  strojovým zápisem, ne rychlost.
- Crate `13.20.0`, ABI `0x000D3C00`, DLL
  `B4225CF299E1F69D747A2A642CC670736B5CBFA906A6EC55602F2717777B6C51` / 767 488 B.
  Vzhled ani UI se nezměnily.

## Dávky 72-98 (17.76.0-17.100.0) – zkráceně

Detaily, čítače a nástrahy jsou v CHANGELOGu a ve sdílené poznámce AI Memory.

- 98 / 17.100.0 (`a2a57f7`, record `72e8687`): brána privileged spouštění
  rozhoduje v `privileged_gate.rs` – parita 86/86 (43 přijato / 43 zamítnuto,
  85 verdiktů jádra), řídící znaky zamítá `ValidateRequest` dřív než pravidla,
  0,64× = pokrytí. Nález mimo port: reset na DHCP (`source=dhcp`) schválená
  smlouva zamítá – čeká na rozhodnutí zadavatele. Crate 13.19.0, ABI
  `0x000D3B00`.
- 97 / 17.99.0 (`789ffe9`): katalog upstream resolverů se skládá v jádře
  (`dns_upstream.rs`) – 4 searche nad cizím textem, 0 rozdílů nad živým
  dokumentem 62 188 B (226 verdiktů, 3 bez verdiktu), 1,51× ale přes FFI
  rozdíl spotřebuje, tedy jen pokrytí. `Uri.TryCreate` ořízne okraje, bere
  `\\` jako `/` a prázdný port = výchozí port schématu. Crate 13.18.0, ABI
  `0x000D3A00`.
- 94-96 / 17.94.0-17.98.0 (`cdce16d`, `1761121`, `16806ca`): rádek
  `NTFS 8.3 names` popisuje číslici „volume state is: N" škálou politiky,
  takže na C: hlásil opak toho, co dovozuje `fsutil` – teď čte kotvenou
  souhrnnou větu. Inventura ovladačů se čte v tomto procesu (SetupAPI
  110-160 ms proti 345-374 ms režii workeru), export má `cancel` čtený jednou
  na zařízení a zrušený průchod odpoví `-1`. Revalidace aktivního schéma
  přešla z `powercfg /getactivescheme` (20,2 ms) na `PowerGetActiveScheme`
  (0,101 ms) = 200×. `defrag /A` zamítnuto sondou: na 26300 chybí
  `defragapi.dll` a verdikt odpovídá službě `defragsvc`.
- 91-93 / 17.93.0-17.95.0 (`8ee5461`, `be708cc`, `5cad921`, `9273710`): třináct
  otázek nad textem nástroje, který už volající drží, tři kodeky v `clixml.rs`
  a hranici slova hlídá `word_class_table.rs` (oracle `[regex]'\b='`;
  `U+200C`/`U+200D` se liší oproti `\w`). 941 418 + 1 332 004 + 948 597
  srovnání, 0 rozdílů = nic se nezrychlilo. Zákon: pravidlo nad stringem
  v paměti nezrychlí, jen tam, kde nahradí launch procesu. Crate
  13.13.0-13.15.0, ABI `0x000D3800`.
- 82-90 / 17.85.0-17.92.0: rozbalení `DisplayName`, cílový dotaz na identitu
  balíčku (398 identit, 45,9 → 0,30 ms), `powercfg /aliases` (33/33,
  58,8 ms → 7,58 µs), `compact` (421/421), `wevtutil cl` (317 kanálů, 27,94×),
  kodér tabulky `winget upgrade` (714 id, 0 rozdílů). Crate 13.11.0-13.12.0.
- 72-80 / 17.76.0-17.84.0: úklid diagnostiky (45 markerů, 147,4 MB), bílé
  bliknutí při otevírání/zavírání (`hbrBackground` třídy `Win32Window`), read
  kandidáti uzavřeni měřením, DF test bez `ping.exe`, memoizace
  `DebloatSearch.Normalize`, IPv4 zápis MTU, brána seedne Core
  (`RELEASE_HOST_PUBLISH_MS 3966 → 846`), `PlanLogos` bez dvojího WinRT čtení
  (275 → 191 ms), kořen balíčku z `PackageRootFolder` (81/81 ikon).

## Still open

- Co z textu zbývá: `GTweakLocalScriptService` sken `https?://…` a JSON/admise
  deníky – tam je povinný předpoklad ruční strict JSON reader, crate
  `serde_json` nemá. Zákon z dávek 93, 98 a 99: portuje se jen launch procesu
  nahradit, nebo fail-closed hranice; zrychlení textového pravidla není důvod.
- „Proces na položku" zbývá už jen `defrag /A` (zamítnuto měřením: na 26300
  chybí `defragapi.dll`). Inventura 175 launchů je jinak fallbacky a mutacemi;
  read strana workeru je proměřená a uzavřená.
- Zbylé nástroje jsou produkt nebo brána: `winget` (struktura jen v COM API),
  `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` guard před extrakcí
  ovladačů, `whoami /groups` ověření tokenu, `GTweakLocalScriptService`
  spouští skripty uživatele. U privilegovaných startů i u Default Guardu už
  rozhoduje jádro, samo spuštění a zápis zůstávají. Registry mutace zůstávají
  na trvanlivém zápisu.
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  spuštěná nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API a je poslední; reálný čas otevření
  a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Pokrytí (ne rychlost), přeříkáno po davce 99: C# 162 946 ř. (`src/**/*.cs`
  bez `obj`/`bin`), z toho `MainWindow*.cs` 46 969 = vzhled a `Services/`
  108 211; Rust 28 593 ř. (`native/**/src/*.rs` bez `target`) a 359 unikátních
  `#[no_mangle]` exportů.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91×,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
