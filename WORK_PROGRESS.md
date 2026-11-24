## 17.103.0 - 24. 11. 2026, Dávka 100 (vydáno jako 17.102.0): Klasifikace akcí a strážných seznamů odpovídá z jádra

- Tři seznamy rozhodují o bezpečnosti: `PrivilegedActions` (která akce jen s
  právy správce), `HandledActions` (kterou host vůbec dispatchuje) a
  `CriticalServiceDenylist` + `CriticalServiceFragments` (které službě se
  nesahovat). Nově `worker_actions.rs` (33 + 37) a `critical_service.rs`
  (38 + 16) se třemi exporty; `-1` nechává odpovědět nedotčená managed pravidla.
  Crate `13.21.0`, ABI `0x000D3D00`.
- Parita nad korporusem jmen: 583 verdiktů zodpovězených jádrem
  (ELEVATION 189, HANDLED 226, CRITICAL 168), 0 rozdílů; kopie tabulek se
  obousměrně porovnala s produkcí (33/37/38/16, 0 rozdílů) a všech 33
  privilegovaných akcí je zároveň dispatchovaných. Jádro odpovědělo a 6× odmítlo,
  fallback je tedy změřený, ne jen zachovaný.
- Hranice se dokládají: text s vnitřní nulou předměstí odmítne 4/4 a syrový
  export by u 2 z nich přečetl useknuté jméno (= stráž je účelná), null pointer
  je `-1`, čtecí strop 1 048 575 platí přesně na hranici a obří jméno za ní
  stále dostane managed verdikt.
- ASCII brána je opravená podle měření, ne podle domněnky: `OrdinalIgnoreCase`
  nesloží `ſ`/`ı` na ASCII (`ascii_fold_would_mislead=0`), ale
  `IsCriticalService` nad U+007F volí větev s `ToLowerInvariant`, která
  U+212A rozloží na `k` a řekne „kritická“, kdežto ignore-case větev řekne
  opak (`managed_branches_disagree=1`). Proto jádro nad U+007F mlčí.
- Poctivé měření: 382 lookupů managed 0,027 ms proti jádru 2,105 ms
  (~5,5 µs na dotaz) – tenhle port cestu NEurychluje, přesunul rozhodnutí do
  jádra. Dopad na produkci ~1 ms na stovky kontrol v pasu řádově stovek ms.
- Redundance: `!IsNullOrWhiteSpace(action)` v `RequiresElevation` nemůže změnit
  verdikt (7 formulací shodně nepravda, 5 už zodpovídá jádro, 2 odmítne).
- Vydáno: commit `8e1f680`, brána `RELEASE_OK total=134,87s`, instalátor SHA
  `D5C314004E34205B690139CFF02CB4A37F52B291DDEB8D7164A2DC56E3394AA3`,
  EXE `17.102.0.0` / HKLM `17.102.0`, DLL
  `BAB8719622CC1F0E10D6655E281D67CBFF332B6CD0509E3DC59A3C6E1E84F418` /
  772 608 B (v adresáři instalace shodná s `NATIVE_BUILD_OK`), 116+43.
  `devtools/probe-worker-actions-native.ps1` je sonda na tento stav. Vzhled ani
  UI se nezměnily.

## Dávky 72-99 (17.76.0-17.101.0) – zkráceně

Detaily, čítače a nástrahy jsou v CHANGELOGu a ve sdílené poznámce AI Memory.

- 99 / 17.101.0: rozhodovací tabulka Default Guardu je data v jádře
  (`default_guard.rs`, 11 pravidel × 8 skupin, čtyři exporty) – parita nad
  maticí 4 356 verdiktů s 0 rozdíly, 624 verdiktů jádra a 5 odmítnutí.
  Nástraha: přes hranici leze vykreslený text a číslo druhu, nikdy CLR typ.
  0,33× (tři dotazy na řádek) = pokrytí. Crate 13.20.0, ABI `0x000D3C00`.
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
- Pokrytí (ne rychlost), přeříkáno po davce 100: C# 162 992 ř. (`src/**/*.cs`
  bez `obj`/`bin`), z toho `MainWindow*.cs` 46 969 = vzhled a `Services/`
  108 257; Rust 29 014 ř. (`native/**/src/*.rs` bez `target`) a 362
  `#[no_mangle]` exportů (359 z davky 99 + 3 nové, žádné duplikované jméno).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91×,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
