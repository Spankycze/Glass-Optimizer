## 17.104.0 - 24. 11. 2026, Dávka 101 (vydáno jako 17.103.0): Šest strážných textových pravidel odpovídá jádro

- Fail-closed hranice před rozbalením, zásahem nebo stažením: členové archivu
  a typy položek, jméno služby pro pozastavení, cesta naplánovaného úkolu,
  oficiální prefix installeru, 40místý commit. `entry_guard.rs`,
  `name_rules.rs`, `release_guard.rs`, šest exportů, crate `13.22.0`,
  ABI `0x000D3E00`.
- Parita 439 verdiktů nad šesti korporusem (ENTRY 339 = matice 52 jmen × 6
  předpon + řádky produkčního `RunArchiveEntrySmoke`), 0 rozdílů; jádro
  zodpovědělo 403, 36 odmítnuto, 93 přijato / 346 zamítnuto.
- Hranice měřeny: null pointer `-1`, vnitřní nula odmítnuta 6/6, čtecí strop
  1 048 575 odpoví a za ním už ne, BMP sweep 63 360 jednotek × 95 ASCII jehel
  `ascii_fold_would_mislead=0` (svědčí pro to, že nad U+0080 může jádro
  odpovědět `false` bez tabulky), astral liší délkou.
- Kde zůstává managed, má důvod: `IsNullOrWhiteSpace` / `IsPathRooted` /
  `Split('.')[0]` jsou gramatika .NET runtime (naměřeno: `C:relative\x` i `C:`
  kořenové, `a:bat` ne) a výjimka archivu pojmenovává segment - odmítnutý člen
  proto ještě projde segmenty v managed kódu, přijatý ne.
- Poctivé měření: verdikt 0,01-0,30 µs managed proti 0,11-0,47 µs primému
  exportu, poměr 0,09x-1,60x => pokrytí, žádná řádová výhra.
- Oprava plánování: handoff uváděl `GTweakLocalScriptService` se skenem
  `https?://` - soubor ho neobsahuje (regex je v `GTweakToolsetService` nad
  staženým HTML, tedy HTTP produktová cesta, ne portní kandidát).
- Vydáno: commit `13f2c3a`, brána `RELEASE_OK total=131,83s`, instalátor SHA
  `F8D395B29A15AA311C9FD5514407F5B4C6AF87F84493D786B1363434259B29DD`,
  EXE `17.103.0.0` / HKLM `17.103.0`, DLL
  `CEFE8019D7A823A6FBCD73A88BA8B898C9AABF6DCC262597866AD3D7CAF87D70` /
  778 240 B (v adresáři instalace shodná s `NATIVE_BUILD_OK`), 24+43 v bráně.
  Sonda `devtools/probe-guards-native.ps1`. Vzhled ani UI se nezměnily.


## Dávky 72-100 (17.76.0-17.102.0) – zkráceně

Detaily, čítače a nástrahy jsou v CHANGELOGu a ve sdílené poznámce AI Memory.

- 100 / 17.102.0 (`8e1f680`): klasifikační seznamy jsou data v jádře
  (`worker_actions.rs` 33 + 37, `critical_service.rs` 38 + 16) – parita 583
  verdiktů s 0 rozdíly, 6 odmítnutí, tabulky porovnané obousměrně s produkcí.
  Nástraha: `IsCriticalService` nad U+007F volí větev s `ToLowerInvariant`,
  která rozloží U+212A jinak než ignore-case větev – proto jádro nad U+007F
  mlčí. 5,5 µs na dotaz = pokrytí, ne zrychlení. Crate 13.21.0, ABI
  `0x000D3D00`.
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

- „Proces na položku" zbývá už jen `defrag /A` (zamítnuto měřením: na 26300
  chybí `defragapi.dll`). Inventura 175 launchů je jinak fallbacky a mutacemi;
  read strana workeru je proměřená a uzavřená.
- Zbylé nástroje jsou produkt nebo brána: `winget` (struktura jen v COM API),
  `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` samo, `whoami /groups`
  ověření tokenu, `GTweakLocalScriptService` spouští skripty uživatele.
  U privilegovaných startů, Default Guardu, klasifikačních seznamů i šesti
  strážných textových pravidel už rozhoduje jádro; samo spuštění a zápis
  zůstávají. Registry mutace zůstávají na trvanlivém zápisu.
- Další krok: inventura zbylých managed bezpečnostních pravidel nad textem,
  který volající už drží (`SanitizeFileName`, `LooksLikeDirectDownload`,
  ověřování argumentů privilegovaného spouštěče). Zákon z dávek 93, 98-101:
  portuje se jen launch procesu nahradit nebo fail-closed hranice;
  `Uri`/path gramatika a HTTP produktová cesta (`GTweakToolsetService` sken
  staženého HTML) zůstávají managed.
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  spuštěná nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API a je poslední; reálný čas otevření
  a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Pokrytí (ne rychlost), přeříkáno po davce 101: C# 163 067 ř. (`src/**/*.cs`
  bez `obj`/`bin`), z toho `MainWindow*.cs` 46 969 = vzhled a `Services/`
  108 332; Rust 29 718 ř. (`native/**/src/*.rs` bez `target`) a 368
  `#[no_mangle]` exportů (362 z davky 100 + 6 nových, žádné duplikované jméno).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91x,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
