## 17.105.0 - 24. 11. 2026, Dávka 102 (vydáno jako 17.104.0): Tři tabulky jmen, nad kterými rozhoduje mazání, odpovídá jádro

- Chráněné cache adresáře (`SafeTempCleanupService`, 9 jmen), komponenty, které
  build 26100 odebral (`WindowsComponentCatalogPolicy`, 5 jmen), a dvě jména
  kořenu, která si startup cleanup smí vzít na sebe
  (`DataRootCleanupService`, 2 jména). `protected_names.rs`, tři exporty, crate
  `13.23.0`, ABI `0x000D3F00`. Důvod: omyl ve svolující straně smaže data.
- Parita 396 verdiktů, 0 rozdílů: 207 v pěti trecích korpusů (167 odpovědí
  jádra, 40 bez verdiktu, 64 přijato / 143 zamítnuto; odstrojené komponenty ve
  čtyřech stavbách 22 000 / 26 099 / 26 100 / 26 300), 183 v diffu tabulek
  (16/16 členů přijato, z 167 mutací ani jedna, 32 odmítnuto) a 6 případů nad
  skutečnými adresáři. Sonda `devtools/probe-protected-names-native.ps1`.
- Brána nad U+007F má důvod i cenu: `fold_unit` skládá ſ→S a ı→I, managed
  `OrdinalIgnoreCase` ne (3 příklady, `managed_shoduje=0`); sweep 65 408
  jednotek BMP včetně surrogate proti 40 jehlám, které tabulky opravdu
  obsahují, dal `ascii_fold_would_mislead=0` => odmítnutí nikdy nezadrží shodu.
- Zůstalo managed s důvodem: vyňatí jména z cesty je gramatika cest,
  `build >= 26100` je srovnání verzí a existence / reparse / prázdnost adresáře
  je dohled nad souborovým systémem - textová odpověd to nenahradi.
  Měření (31-52 vstupů × 200): 0,01-0,02 µs managed proti 0,79-1,56 µs primému
  exportu => pokrytí, žádná řádová výhra.
- Vydáno: commit `a6b6910`, brána `RELEASE_OK total=128,54s`, instalátor SHA
  `B913197E108AA8130DB5410872F3AD323EF62792B7F25776EA6E94DA25B24A4A`,
  EXE `17.104.0.0` / HKLM `17.104.0`, DLL
  `762CEE2C5312E9EDA3F28EB1F27B3032E2DEC4318E3F674F75F7B71C2EF1EFEE` /
  779 264 B (shodná s `NATIVE_BUILD_OK`), 24+43 v bráně. Vzhled ani UI
  se nezměnily.


## Dávky 72-101 (17.76.0-17.103.0) – zkráceně

Detaily, čítače a nástrahy jsou v CHANGELOGu a ve sdílené poznámce AI Memory.

- 101 / 17.103.0 (`13f2c3a`): šest strážných textových pravidel před rozbalením,
  zásahem nebo stažením odpovídá jádro (`entry_guard.rs`, `name_rules.rs`,
  `release_guard.rs`) – parita 439 verdiktů s 0 rozdíly. Kde zůstává managed,
  má důvod: `IsNullOrWhiteSpace` / `IsPathRooted` / `Split('.')[0]` jsou
  gramatika .NET runtime. Crate 13.22.0, ABI `0x000D3E00`.
- 100 / 17.102.0 (`8e1f680`): klasifikační seznamy jsou data v jádře
  (`worker_actions.rs`, `critical_service.rs`) – parita 583 verdiktů, 0
  rozdílů. Nástraha: `IsCriticalService` nad U+007F volí větev s
  `ToLowerInvariant`, která rozloží U+212A jinak než ignore-case větev – proto
  jádro nad U+007F mlčí. Crate 13.21.0, ABI `0x000D3D00`.
- 99 / 17.101.0: rozhodovací tabulka Default Guardu je data v jádře
  (`default_guard.rs`, 11 pravidel × 8 skupin) – matice 4 356 verdiktů, 0
  rozdílů. Přes hranici leze vykreslený text a číslo druhu, nikdy CLR typ.
- 98 / 17.100.0 (`a2a57f7`, record `72e8687`): brána privileged spouštění
  rozhoduje v `privileged_gate.rs` – parita 86/86; řídící znaky zamítá
  `ValidateRequest` dřív než pravidla. Nález mimo port: reset na DHCP
  (`source=dhcp`) schválená smlouva zamítá – čeká na rozhodnutí zadavatele.
- 97 / 17.99.0 (`789ffe9`): katalog upstream resolverů se skládá v jádře
  (`dns_upstream.rs`) – 0 rozdílů nad živým dokumentem 62 188 B.
  `Uri.TryCreate` ořízne okraje, bere `\\` jako `/` a prázdný port = výchozí
  port schématu.
- 94-96 / 17.94.0-17.98.0: rádek `NTFS 8.3 names` lhal – teď čte kotvenou
  souhrnnou větu. Inventura ovladačů v tomto procesu (SetupAPI 110-160 ms),
  export má `cancel` čtený jednou na zařízení. Revalidace schéma přešla z
  `powercfg` (20,2 ms) na `PowerGetActiveScheme` (0,101 ms). `defrag /A`
  zamítnuto: na 26300 chybí `defragapi.dll`, verdikt odpovídá `defragsvc`.
- 91-93 / 17.93.0-17.95.0: třináct otázek nad textem nástroje, tři kodeky v
  `clixml.rs`, hranice slova v `word_class_table.rs` (oracle `[regex]'\b='`;
  `U+200C`/`U+200D` se liší oproti `\w`). 2 822 019 srovnání, 0 rozdílů = nic
  se nezrychlilo. Zákon: pravidlo nad stringem v paměti nezrychlí, jen tam,
  kde nahradí launch procesu. Crate 13.13.0-13.21.0 v davkách 91-100.
- 72-90 / 17.76.0-17.92.0: rozbalení `DisplayName`, cílový dotaz na identitu
  balíčku, `powercfg /aliases`, `compact`, `wevtutil cl`, kodér tabulky
  `winget upgrade`; úklid diagnostiky (45 markerů, 147,4 MB), bílé bliknutí
  při otevírání/zavírání (`hbrBackground` třídy `Win32Window`), read kandidáti
  uzavřeni měřením, DF test bez `ping.exe`, memoizace
  `DebloatSearch.Normalize`, IPv4 zápis MTU, seed Core v bráně, `PlanLogos`
  bez dvojího WinRT čtení, kořen balíčku z `PackageRootFolder`.

## Still open

- „Proces na položku" zbývá už jen `defrag /A` (zamítnuto měřením: na 26300
  chybí `defragapi.dll`). Inventura 175 launchů je jinak fallbacky a mutacemi;
  read strana workeru je proměřená a uzavřená.
- Zbylé nástroje jsou produkt nebo brána: `winget` (struktura jen v COM API),
  `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` samo, `whoami /groups`
  ověření tokenu, `GTweakLocalScriptService` spouští skripty uživatele.
  U privilegovaných startů, Default Guardu, klasifikačních seznamů, šesti
  strážných textových pravidel i třech tabulkách jmen, nad kterými rozhoduje
  mazání, už rozhoduje jádro; samo spuštění a zápis zůstávají. Registry mutace
  zůstávají na trvanlivém zápisu.
- Další krok: inventura zbylých managed bezpečnostních pravidel nad textem,
  který volající už drží (`SanitizeFileName`, `LooksLikeDirectDownload`,
  ověřování argumentů privilegovaného spouštěče). Zákon z dávek 93, 98-102:
  portuje se jen launch procesu nahradit nebo fail-closed hranice;
  `Uri`/path gramatika a HTTP produktová cesta (`GTweakToolsetService` sken
  staženého HTML) zůstávají managed.
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  spuštěná nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API a je poslední; reálný čas otevření
  a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Pokrytí (ne rychlost), přeříkáno po davce 102: C# 163 114 ř. (`src/**/*.cs`
  bez `obj`/`bin`), z toho `MainWindow*.cs` 46 969 = vzhled a `Services/`
  108 379; Rust 30 038 ř. (`native/**/src/*.rs` bez `target`) a 371
  `#[no_mangle]` exportů (368 z davky 101 + 3 nové, žádné duplikované jméno).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91x,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
