## 17.45.0 — 22. 11. 2026, Dávka 30 (dokončena, vydáno 17.44.0, commit `5f90885`): inventura Task Scheduler v Rustu
- Nový `src/tasks.rs` + export `spanky_get_task_inventory_utf8(enrich, cancel, buffer, capacity)`
  vrátí celý strom plánovaných úloh jako řádky `path\tenabled\tstartup\tcommand` v jednom průchodu.
  Managed walk řešil každé `Path`/`Enabled`/`Xml` přes `dynamic`, tedy binder lookup PLUS
  `IDispatch::GetIDsOfNames` na každou vlastnost; Rust volá přímo slot v tabulce a XML se skenuje
  uvnitř BSTR, které už scheduler alokoval — definice úlohy nikdy nevznikne jako managed string.
- **Kolekce se sbírají přes `IEnumVARIANT` po dávkách**, ne `Item(i)` dispatch na položku.
  Velikost davky změřena: 16 → 75,4 ms, 64 → 71,8 ms, 256 → 76,8 ms, takže `ENUM_CHUNK = 64`.
  Každou zaplněnou variantu uvolňuje `VariantClear` i na cestě selhání, protože `VARIANT` nemá
  destruktor — bez toho by každý polling nechal referenci na úlohu.
- **Parita `rows=188/188 mismatch=0`** v obou režimech, opakovaně, týž proces, tutáž Release.
- **A/B ve stejném buildu:** `1,134x` bez enrich, `1,082x` s enrich. V aplikaci (254 úloh,
  `TASK_COM_WALK_DIAG`) media `92,4 → 75,5 ms` a `172,6 → 127,0 ms`, označeno `source=native`.
  **Leak probe:** 300 bohatých inventářů za sebou, working set +3 MB, `gc_after=0 MB`.
- **Brána:** první průchad padl na `changelog-current-release-is-first` (Expected 17.44.0, got 17.43.0) — chyběl úvodní blok `CHANGELOG.md`, což je vázaná součást release, ne nová diagnostika. Pak `RELEASE_OK total=115,73s`, full-test `BUILD_CHECKPOINT_OK kind=test-full built=17.44.0` (91,99 s), `--task-scheduler-basic-smoke` i `--task-scheduler-backend-smoke` exit=0. Installer SHA-256 `65494A3A…`, `INSTALL_EXIT=0`, live gate `InstalledVersion=17.44.0.0`. Varování (neblokující): `RELEASE_PERFORMANCE_REGRESSION smoke-software-updater 11 400 ms vs median 4 810 ms` — síťový updater, nesouvisí s read-path této dávky.
- `TaskSchedulerComService.GetAll` je native-first s fail-closed fallbackem: žádný verdikt →
  stávající managed walk; po zrušení už se managed walk nespouští
  (`token.ThrowIfCancellationRequested()`). Dekódování `<Command>` zůstává na jednom místě —
  `DecodeCommand` a `TryExtractCommand` ho teď jen zavolá.
- **Záludnost:** `Schedule.Service` se musí resolvoval za běhu přes `CLSIDFromProgID`. CLSID z hlavičky
  (`{42ACB851-…}`) se v registru tohoto stroje vůbec nevyskytuje a `CoCreateInstance` na něm vrátil
  `REGDB_E_CLASSNOTREG`; odhalil to jen dočasný HRESULT trace, který se před bránou smazal.

## 17.44.0 (cyklus) — 21. 11. 2026, Dávka 29 (změřena a zamítnuta): tree read registry v Rustu
- `spanky_read_registry_children_utf8` (ABI `0x000D2300`) drží paritu (`checked=7 bad=0` proti
  `winreg`), ale **C# A/B ve stejném buildu prohrál: 4,335 vs 9,374 ms (0,46x)** — managed udělá
  táž volání (open + N point lookups) a snapshot navíc staví text a marshallová i jména, o která
  nikdo nežádá. Zdroje vráceny na `df0455a` (QualityTests 43/43), experiment uložen v
  `artifacts/.cache/b29_rejected_tree_read.patch` pro širší tvar (stovky jmen, málo childů).
- **Cross-language oracle tady nemůže rozhodnout:** Python `winreg` ukázal 1,79x ve prospěch Rustu,
  protože `winreg` je výrazně pomalejší než `Microsoft.Win32.Registry`.

## 17.44.0 — 21. 11. 2026, Dávka 28 (dokončena, vydáno 17.43.0, commit `df0455a`)
- `src/reg_values.rs` (`spanky_read_registry_key_values_utf8`, řádky `name\tkind\tdata` po jednom
  openu): devatenáct reálných klíčů **1,148 vs 3,047 ms (2,65x)**; `src/ver_info.rs`
  (`spanky_get_version_info_utf8` přes `version.dll`) **2,115 vs 3,771 ms (1,78x)** na třech
  místech místo `FileVersionInfo.GetVersionInfo`. Parita `checked=16 ok=16`, inventář nezměněn
  `apps=28 system=54 total=82`.
- Defekty, které chytil probe, ne kompilátor: MULTI_SZ smí ztratit jen terminator seznamu
  (`PendingFileRenameOperations` má druhý člen dvojice záměrně prázdný); `HARDWARE` enumeruje
  DWORD jako 1 bajt → odmítnout verdikt místo nula-padded čísla; `RegEnumValueW` hlásí přeplnění
  jména i dat týž kód, takže musí růst oba buffery.
- Závod v aggregate procesů blokoval bránu (exit=72): snapshot rostl mezi měřením a naplněním →
  opakovat naplnění na požadovanou velikost (pod `cmd.exe` **183/400 bez verdiktu před, 1/400 po**).
- TRIM: `NtfsDisableDeleteNotify` na tomhle stroji neexistuje; absentní hodnota znamená **zapnuto**
  (default, potvrzeno `fsutil behavior query DisableDeleteNotify` = `NTFS = 0`), přítomná vyhrává.
- Brána 17.43.0: `RELEASE_OK total=107,44s`, full-test 91,29 s, CoreTests **116/116**,
  QualityTests **43/43**, installer SHA-256 `11AD5F38…`, `INSTALL_EXIT=0`, `APP_VERSION=17.43.0.0`,
  nainstalovaná native DLL `0D77070E…`. Commit `df0455a` obsahoval i 25 modulů deklarovaných v
  `lib.rs`, které se nikdy neuložily — HEAD šel sestavit až po nich.

## Předchozí ověřené dávky
- 27 (17.42.0): `src/dir_walk.rs` / `spanky_get_directory_usage_utf8` — soubory, bajty, adresáře,
  reparse i depth-limit v jednom průchodu. `--catalog-audit-smoke` **40,22 → 2,81 s**, full-test
  **121,68 → 101,15 s**; oracle `os.scandir`+`os.stat` na `%TEMP%` (145 479 souborů, 22 249,7 MB,
  34 reparse) `parity=OK`; zrušení i depth-limit = **žádný verdikt**. `ClearVerifiedAsync` zůstává
  managed (potřebuje cesty).
- 26 (17.41.0): read-back schématu + `spanky_read_service_registry_utf8` (6 sloupců, jeden open) pro
  4 čtenáře; `PARITY checked=783 mismatch=0`, 220 služeb `7,09 vs 9,26 ms`, `powerMs=1` ve 32/34.
- 25–1 (17.40.0 … starší): `gpuMs` **114–168 → 7–9 ms** filtrem už v `SetupDiGetClassDevsW`
  (neznámá třída **není chyba** → guard); 24 (17.39.0) 24 míst + `ReadCimRows` →
  **223,41 → 109–117 ms**; 22 `file_meta.rs`, 21 `authenticode.rs`, 20 `wmi_events.rs`,
  19–1 tachometr, NIC TSV, MediaConnectState, Memory Compression, SystemRestore, inventář disků
  bez admina, .NET 10→11.

## Otevřené
- **Záměrné managed fallbacky:** `user32` (okénka volání WinUI), `gdi32`, message pump, tray menu,
  HID feature report a process-wait jsou event-driven — Rust hop tam latenci přidává, ne ubírá.
  Po prověření zamítnuty bulk `net_adapter_cim` a přepis parse TSV.
- **Dávka C (mutace, jen s výslovným souhlasem):** `CreateRestorePoint`, MMAgent Enable/Disable,
  binding enable/disable, `ApplyRegistryValues` put, pagefile `Win32_ComputerSystem` `Put`,
  `advapi32` tokeny/služby — vždy s read-back a důkazem vratnosti.
- Debloater úplně nakonec; MTU setter bez důkazu persistence neměnit; čtyři `Never` v power plánu
  (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE` na AC) beze změny.
- `--keyboard-activation-smoke` a `--section-tab-smoke` závisí na reálném foreground → při selhání
  ověřit `*-audit.ps1`. Ve `RustNativeCore.cs` zůstávají dva volané-nikoli
  `TryReadServiceRegistryCell` / `…Number` (souběžná relace je potřebuje).
  `src/SpankyOptimizer.Core/Contracts.cs` a `MainWindow.Workloads.cs` **neupravovat** — cizí práce.
