## 17.109.0 - 24. 11. 2026, Dávka 107 (bez vydání): inventura launchů uzavřena měřením

- Mechanická + ruční triáze 143 míst `ProcessRunner.Run*`: 29 native-first,
  9 pojmenované fallbacky, 54 mutací nástrojem, 50 produkt/harness, 1 runner.
  Na read straně zbývá jediné primární čtení přes proces – `bcdedit /enum
  {current}` (dvě místa) – a `fsutil 8dot3name query C:`, které už zamítnuto
  měřením (per-volume nastavení v registru není).
- Probe BCD: manifest `requireAdministrator`, elevovaný hive
  `HKLM\BCD00000000` otevírá a čte `Objects\{guid}\Description\Type`,
  neelevovaně ACCESS_DENIED; `Elements` přes managed `OpenSubKey`
  vyjmenovat nešly, proto port nemá dokázaný přístup k hodnotám.

## 17.109.0 - 24. 11. 2026, Dávka 106 (vydáno jako 17.108.0): Read gate registrace mostu odpovídá jádro

- `HardwareTelemetryBridgeService.Snapshot.cs`: obě brány se ptaly, zda je
  privilegovaná úloha registrována, přes `schtasks /Query /TN <název> /FO LIST`;
  nově přes `spanky_get_task_state` (`TryVerifyTaskRegistration`), bez procesu.
  Jedno čtení 24,75 ms versus 0,50 ms (řádově 50×; native číslo zahrnuje i
  P-Invoke režii sondy). ABI beze změny `0x000D4200`, crate `13.26.0` - se
  starší DLL wrapper vrátí „žádný verdikt" a nástrojová cesta zůstává.
- Měřením nalezena chyba verdiktu: `state` porovnávalo s `0x80070490`, ale
  `GetTask`/`DeleteTask` odpoví na neregistrované jméno `0x80070002` (úlohy jsou
  XML soubory) a `GetFolder` týmž kódem na neexistující složku. Verdikt
  „neexistuje" tedy nikdy nevznikl a `delete` nesložil „už odstraněno" do 0.
  `tasks::is_absence` nyní pokrývá `0x80070002`, `0x80070490`, `0x80041325`;
  odepřený přístup a nečitelná vlastnost zůstávají `-1`, aby brána nemohla
  vyvodit absenci z neúspěšného čtení.
- Parita `PROBE_TASK_LIFECYCLE_OK` (`devtools/probe-task-lifecycle-native.ps1`,
  elevated - produkční gate běží jen se stejnými právy): 37 jmen, 0 rozdílů,
  23× registrováno, 8× absence, 3× bez verdiktu (prázdné, bílé, 300 znaků -
  tam se tool path spouští dál). `BRIDGE_READ toolExit=0 nativeFlags=3`.
- Zůstává nástrojové, zdůvodněno: `/Create` (RegisterTask odmítá SYSTEM subjekt
  psaný ne-SYSTEM procesem, změřeno `0x80041318`), `/End` a `/Run` (mutace bez
  exportu, paritu by dal jen stop/start živé SYSTEM úlohy).
- Nástrahy: `DllImport` bez `CharSet.Unicode` marshaluje ANSI → jádro čte smeti →
  `-1` pro všechna jména, což vypadá jako selhání jádra; `[void] Cmdlet` je
  parse error, `Stopwatch::new()` neběží (StartNew); elevated `Start-Process`
  s `-Verb RunAs` nelze kombinovat s `-RedirectStandardOutput`; pod elevated
  context se `WindowsApps\pwsh` alias nerozřeší - hostit sondu v `powershell.exe`.
- Vydáno: obsahový commit `f19ac69`, brána `RELEASE_OK total=135,94s`
  (`17.108.0 -> 17.109.0`), instalátor SHA
  `8860C1D0A0B919F15CF7E9E943E4BFFE121D14BC46769128A762EE5970F71F65` (47,00 MB),
  EXE `17.108.0.0`, HKLM `17.108.0`, DLL
  `7A3BEDE4E7897520DB83556607737E48222A0016F5C24A39E4E0E14B4A11042E` /
  802 816 B, CoreTests 116/116 (24 v bráně + 92 cíleně), QualityTests 43/43.
  Živý `hardware.log` po instalaci: 0 chyb, 0 „requires task verification".
  Vzhled ani UI se nezměnily.

## Dávky 72-105 (17.76.0-17.107.0) – zkráceně

Detaily, čítače a nástrahy jsou v CHANGELOGu a ve sdílené poznámce AI Memory.

- 105 / 17.107.0 (`f26cc6c`): tři brány stráže power plánu (`power_guard.rs`) -
  komu patří akce `Exec`, který řádek stavového logu dokládá dokončený běh, a
  zda hodnota BCD v read-backu `bcdedit /enum {current}` pořád je. Parita
  327 838 verdiktů, 0 rozdílů. Nález: `\s` ≡ `char.IsWhiteSpace` (oba zahrnují
  U+2028/U+2029), dvě tabulky v jádře splynuly.
- 103 / 17.105.0 (`c6120cd`): předpony cest úloh, jména služeb a sekce enginu
  v `safety_tiers.rs` (4 exporty, parita 540 verdiktů). Jádro poprvé nad
  U+007F neodmítá, ale odpovídá; jediná ASCII invariantní velká písmena
  mimo ASCII je `017F->S`.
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

- Read strana uzavřena měřením na 143 místech `ProcessRunner.Run*` (viz
  dávka 107 nahoře); `defrag /A` zamítnuto dříve. Fallbacky a mutace zůstávají.
- Zbylé nástroje jsou produkt nebo brána: `winget` (struktura jen v COM API),
  `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil` a `bcdedit /set` privilegovaný zásah, `bcdedit /enum` jako
  jediné read čeká na důkaz přístupu k `Elements`, `tar -tf` samo,
  `whoami /groups` ověření tokenu, `GTweakLocalScriptService` skripty uživatele.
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
