## 17.107.0 - 24. 11. 2026, Dávka 104 (vydáno jako 17.106.0): Čtyři strážci argumentů privilegovaného spouštěče odpovídá jádro

- Instance ID zařízení před `pnputil /remove-device` (`name_rules.rs`,
  `spanky_device_instance_id_is_bus_enumeration`), ověřitelnost manifestu
  aktualizace (`release_guard.rs`, `spanky_github_asset_manifest_is_verifiable`),
  shoda spouštěče s procesem před zabitím (`launcher_names.rs`,
  `spanky_launcher_startup_matches`) a podpora Exostenza u GPU
  (`spanky_gpu_supports_exostenza`). Jde o pravidla nad textem, který volající
  už drží, portovaná kvůli fail-closed hranici: chybný argument nesmí otevřít
  bránu k odstranění zařízení, stažení cizího manifestu ani zabití podobného
  procesu. ABI `0x000D4100`, crate `13.25.0`, 379 exportů.
- Nový princip: prázdná jehla nic neodpovídá - `equals_ascii`/`contains_ascii`
  odmítají prázdnou jehlu, ačkoli managed `Equals("","")` je true; jediná
  prázdná jehla, kterou literál vyprodukuje, je rozbitý ne-ASCII literál a
  chyba nesmí otevřít bránu. Wrapper `CanAskAbout` odmítá null, NUL, LF v
  procesních jménech a argument nad strop 1 048 575 jednotek; ne-ASCII jehla
  spouštěče zůstává managed. C# native-first, managed fallback byte za bytem.
- Parita 524 371 verdiktů, 0 rozdílů: USB 262 164 (20 korpus + sweep 65 536
  BMP jednotek × 4 tvary u `USB\`), MANIFEST 22 (LF/CR/NEL ocásky, ne-ASCII
  algoritmy), LAUNCHER 262 176 (30 fixtur + sweep, české cesty, surrogate
  hranice, 1 100 000 znaků = export -1), EXOSTENZA 9. `PROBE_ARGUMENT_GUARDS_OK`
  (`devtools/probe-argument-guards-native.ps1`). Nástraha sonda: tvary `"_SB"`
  mají 3 znaky, smyčka musí brát `shape.Length`, ne 4.
- Vydáno: obsahový commit `3a5730f`, brána `RELEASE_OK total=140,18s`
  (`17.106.0 -> 17.107.0`), instalátor SHA
  `7ACB86DC8847C10B46E9DB80F11A94E715D825D37BC5118146B01004670550CB` (47,00 MB)
  na ploše, EXE i RuntimeHost `17.106.0.0`, HKLM `17.106.0`, DLL
  `289946E3D7A7ED690898FEC0D146E7DC3286A2CF36B9FC2CF723CAE99B092BF2` /
  794 112 B (shodná s `NATIVE_BUILD_OK` i working tree), 24+43 v bráně,
  CoreTests 116/116, QualityTests 43/43. Vzhled ani UI se nezměnily.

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

## Dávky 72-102 (17.76.0-17.104.0) – zkráceně

Detaily, čítače a nástrahy jsou v CHANGELOGu a ve sdílené poznámce AI Memory.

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
- Pokrytí (ne rychlost), přeříkáno po davce 103: C# 163 273 ř. (`src/**/*.cs`
  bez `obj`/`bin`), z toho `MainWindow*.cs` 46 976 = vzhled a `Services/`
  108 531; Rust 30 570 ř. v 50 souborech a 375 `#[no_mangle]` exportů
  (371 z davky 102 + 4 nové, všech 375 jmen jedinečných).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91x,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
