## 17.108.0 - 24. 11. 2026, Dávka 105 (vydáno jako 17.107.0): Tři rozhodnutí stráže power plánu odpovídá jádro

- `power_guard.rs`: komu z naplanovaných úloh patří akce `Exec` (brána, teprve
  tato odpověď dovoluje úlohu nahradit nebo smazat;
  `spanky_guard_exec_owned_guid_utf16` vrací i GUID vlastního strážce do 37
  jednotek UTF-16), který řádek stavového logu stráže dokládá dokončený běh
  (`spanky_guard_status_line_is_successful`) a zda hodnota BCD, jejímž smazáním
  byl pověřen, v read-backu `bcdedit /enum {current}` pořád je
  (`spanky_bcd_setting_line_present`). Portováno kvůli fail-closed hranici a
  jednomu motoru, ne kvůli rychlosti. ABI `0x000D4200`, crate `13.26.0`.
- Zůstává managed záměrně: rozbor XML (DTD zakázány a velikostní strop má
  managed čtečka), okno 16 KB nad stavovým souborem, `SequenceEqual` nad
  skriptem a text `BuildGuardScript`/`BuildCreateArguments` (produkt, ne verdikt).
- Nález sondy: tabulka regexu `\s` a `char.IsWhiteSpace` je týž seznam jednotek
  - `\s` ≡ `[\f\n\r\t\v\x85\p{Z}]` a `\p{Z}` zahrnuje U+2028/U+2029. Dvojí
  tabulka v jádře splynula v jednu; sweep to byl jediný rozdíl oproti managed
  pravidlu (4 rozdíly na U+2028), test `power_guard` to uzamýká.
- Parita 327 838 verdiktů, 0 rozdílů: E1 36 + E1-SWEEP 131 070 (jednotka za
  `/C`, jednotka mezi skriptem a GUID) + E1-XML 7 (produkční cesta přes XML) +
  E2 36 + E2-SWEEP 65 535 (jednotka v razítku) + E3 84 (3 jména × 28 těl) +
  E3-SWEEP 131 070. Export odmítl 2 (cesta mimo ASCII), wrapper 3 (NUL).
  `PROBE_POWER_GUARD_OK` (`devtools/probe-power-guard-native.ps1`).
- Nástrahy sondy: uzávěrka inicializátoru `List<>` je `};`, ne `];` (chyba se
  objeví až o 20 řádků dál jako CS1001); `Add-Type` kompiluje uvnitř
  single-quoted here-stringu, takže `\u` zůstává C# escape.
- Vydáno: obsahový commit `f26cc6c`, brána `RELEASE_OK total=135,75s`
  (`17.107.0 -> 17.108.0`), instalátor SHA
  `EAECD95526D121093F61D9E9DFD1939C0176A94CC07905947FA92F05F43DEE7B` (47,00 MB)
  na ploše, EXE `17.107.0.0`, HKLM `17.107.0`, DLL
  `B55750CE9B7C7655457DFEE7AF749F47971CF360BB8E5083497F76DB10313F2F` /
  802 816 B (shodná s `NATIVE_BUILD_OK` i working tree), 24+43 v bráně,
  CoreTests 116/116 (92 cíleně), QualityTests 43/43. Varování brány
  `RELEASE_PERFORMANCE_REGRESSION smoke-software-updater` (13 120 ms proti
  medianu 8 474 ms) je síťový smoke, ne změna této davky. Vzhled ani UI
  se nezměnily.

## Dávka 103 (17.106.0 - vydáno jako 17.105.0, obsahový commit `c6120cd`): Tři tabulky tierů zásahu

- Předpony cest úloh (7+7), jména služeb (25+20, `CDPUserSvc_f4a2`) a sekce
  automatického enginu (4 + Explorer + `ai.`) odpovídá `safety_tiers.rs`
  čtyřmi exporty. Čísla úrovní shodná s `TaskSafetyLevel`/`ServiceSafetyLevel`;
  `-1` = „žádný verdikt". Parita 540 verdiktů, 0 rozdílů; 498 vzalo jádro,
  7 padlo na strop. Jádro poprvé nad U+007F neodmítá, ale odpovídá (sweep
  65 408 BMP jednotek proti 26 jehlám: `ascii_fold_would_mislead=0`; jediná
  jednotka s ASCII invariantním velkým písmenem je `017F->S`). Brána
  `RELEASE_OK total=128,54s`, instalátor SHA `97F3548A…24FFD8` (46,99 MB),
  EXE i RuntimeHost `17.105.0.0`, HKLM `17.105.0`, DLL
  `844E1BB8…CD199D9D` / 785 920 B, 24+43 v bráně, CoreTests 116/116.

## Dávky 72-104 (17.76.0-17.106.0) – zkráceně

Detaily, čítače a nástrahy jsou v CHANGELOGu a ve sdílené poznámce AI Memory.

- 105 / 17.107.0: tři brány stráže power plánu (`power_guard.rs`), výše.
- 104 / 17.106.0 (`3a5730f`): čtyři strážci argumentů privilegovaného
  spouštěče (`name_rules.rs`, `release_guard.rs`, `launcher_names.rs`),
  524 371 verdiktů bez rozdílu. Nový princip: prázdná jehla nic neodpovídá.
- 102-101 / 17.104.0 (`a6b6910`) a 17.103.0 (`13f2c3a`): tabulky jmen pro
  mazání (`protected_names.rs`) a šest strážných pravidel (`entry_guard.rs`,
  `name_rules.rs`, `release_guard.rs`). `IsNullOrWhiteSpace`/`IsPathRooted`/
  `Split('.')[0]` zůstávají gramatika .NET runtime. Nad U+007F tu jádro ještě
  odmítalo.
- 100-99 / 17.102.0 (`8e1f680`) a 17.101.0: klasifikační seznamy
  (`worker_actions.rs`, `critical_service.rs`) a Default Guard matice
  (`default_guard.rs`). Nástraha: `IsCriticalService` nad U+007F volí
  `ToLowerInvariant`, která rozloží U+212A jinak než ignore-case.
- 98-97 / 17.100.0 (`a2a57f7`) a 17.99.0 (`789ffe9`): brána privileged
  spouštění (`privileged_gate.rs`) a katalog upstream resolverů
  (`dns_upstream.rs`). Nález mimo port: reset na DHCP zamítnut smlouvou –
  čeká na rozhodnutí zadavatele.
- 94-96 / 17.94.0-17.98.0: rádek `NTFS 8.3 names` čte kotvenou větu; inventura
  ovladačů v procesu; revalidace schématu přes `PowerGetActiveScheme`;
  `defrag /A` zamítnuto (chybí `defragapi.dll`).
- 91-93 / 17.93.0-17.95.0: 13 otázek nad textem nástroje, kodeky v `clixml.rs`,
  hranice slova v `word_class_table.rs`. Zákon: pravidlo nad stringem v paměti
  nezrychlí, jen tam, kde nahradí launch procesu.
- 72-90 / 17.76.0-17.92.0: rozbalení `DisplayName`, cílový dotaz na identitu
  balíčku, `powercfg /aliases`, `compact`, `wevtutil cl`, úklid diagnostiky
  (147,4 MB), bílé bliknutí (`hbrBackground` třídy `Win32Window`), read
  kandidáti uzavřeni měřením, memoizace `DebloatSearch.Normalize`, IPv4 zápis
  MTU, seed Core v bráně, `PlanLogos` bez dvojího WinRT čtení.

## Still open

- „Proces na položku" zbývá už jen `defrag /A` (zamítnuto měřením). Inventura
  175 launchů je jinak fallbacky a mutacemi; read strana workeru je proměřená.
- Zbylé nástroje jsou produkt nebo brána: `winget` (struktura jen v COM API),
  `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` samo, `whoami /groups`
  ověření tokenu, `GTweakLocalScriptService` spouští skripty uživatele.
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  spuštěná nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API a je poslední; reálný čas otevření
  a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Pokrytí (ne rychlost), přeříkáno po davce 105: C# 163 469 ř. (`src/**/*.cs`
  bez `obj`/`bin`), z toho `MainWindow*.cs` 46 969 = vzhled a `Services/`
  108 734; Rust 32 348 ř. v 52 souborech a 382 `#[no_mangle]` exportů
  (379 z davky 104 + 3 nové, všech 382 jmen jedinečných).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91x,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
