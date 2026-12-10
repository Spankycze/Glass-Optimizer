# Spankyho Optimizer — aktuální stav

Sloučený stavový dokument. Kompletní historie verzí je v `CHANGELOG.md`.

## Živý stav

- **Live 10. 12. 2026 09:08:** Vydána a nainstalována verze **`17.307.0`** (zdroj **`17.308.0`**). První vlna rozkladu obřích souborů: členským splitováním odděleno 6 C# souborů (vč. vícedílného `StartupAndSystemServices.SystemServices.cs` → 212 ř. + `Part04–06`); extrahovány fáze z `TickAsync` (`AiSystemResourceManagerService.Tick.cs` 682→283, nové `TickPhases`/`TickWork`), z CLI dispatcherů `App.Cli.Diagnostics/Ui/Tweaks/Pipeline/PowerNetwork` (každá větev vlastní metoda v `*.Smokes*.cs`), z `App.Smoke.cs` (409→131, gaty v `App.Smoke.Gates*.cs`) a Rust `runtime/tick.rs` (538→196 + `tick/phases.rs`/`phases_epp.rs`). Release guardy full-smoke/service-bundle/UI-bundle v `build-release.ps1` rozšířeny o těla extrahovaných helperů. C# `>=300` nyní `26` (z 39), Rust `>=500` jen `latin.rs`. Beze změny chování, ABI ani veřejných exportů (`917/917` + `152/152` testů, `0` warningů).
  - **Brána a instalace:** `RELEASE_OK total=107,71s`, `RELEASE_END_TO_END=137,55s`, `InstallerUiTests 70`, instalátor `B4DB459AC30883B0813BAD1748E42EA2B283ACAA4E5F14F5DADD0EE30252BA01` (`44,89 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.307.0.0`, HKLM `17.307.0`.

- **Live 10. 12. 2026 08:49:** Vydána a nainstalována verze **`17.306.0`** (zdroj **`17.307.0`**). Modularizace Rust modulů 500–599 řádků: rozděleno **25 souborů** (`NativeCore` 20 vč. `ai_maintenance/observation`, `ai_maintenance/feedback`, `process_snapshot/write`, `ps_syntax_rules/syntax` a 4× `tests.rs`; `RuntimeHost` 5: `epp/samples`, `sampler`, `sensors`, `motherboard_sensors`, `tray/hover`) na rodič + `part1`/`part2`, velké inherentní `impl` bloky děleny po metodách, inline testy do `tests.rs`. Rust souborů `631 → 693`, `>= 500` řádků nyní jen `tick.rs` (538, jediná obří metoda) a `net_tables/fold/latin.rs` (528, datová tabulka). Beze změny chování, ABI ani veřejných exportů (`917/917` + `152/152` testů, `0` warningů).
  - **Brána a instalace:** `RELEASE_OK total=99,78s`, `RELEASE_END_TO_END=146,43s`, `InstallerUiTests 70`, instalátor `71FFF256E5696B17C00C42B666E5E7BB8EAFA3079B87C1750C50489388AA72C0` (`44,88 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.306.0.0`, HKLM `17.306.0`.

- **Live 10. 12. 2026 08:39:** Vydána a nainstalována verze **`17.305.0`** (zdroj **`17.306.0`**). Modularizace Rust modulů ≥600 řádků: rozděleno **17 souborů** (`Spanky.NativeCore` 13: `ffi_rules` 876→3 chunky + `pdh_counters`, `network_diagnostics_rules`, `process_runner_rules`, `process_cpu_history`, `sensor_sanity_rules`, `crash_loop_guard`, `reg_batch_restore`, `telemetry_bridge_rules`, `adaptive_process_load`, `atomic_file`, `interrupt_latency`, `bcd_store`; `Spanky.RuntimeHost` 4: `power_plan_guard`, `hardware_bridge`, `time`, `epp/functions` po metodách jediného `impl` bloku) na rodičovský modul (typy/konstanty/importy + re-exporty původních jmen) a `part1`/`part2` podmoduly (funkce/`impl`, `pub(super)`), inline testy přesunuty do `tests.rs`; `hardware_bridge/tests.rs` doplněn o sourozenecké glob importy. Rust souborů `583 → 631`, `>= 600` řádků nyní `0`, `>= 500` `27`. Beze změny chování, ABI ani veřejných exportů (ověřeno `917/917` NativeCore + `152/152` RuntimeHost testy, `0` warningů v lib i test buildu).
  - **Brána a instalace:** `RELEASE_OK total=104,07s`, `RELEASE_END_TO_END=158,42s`, `InstallerUiTests 70`, instalátor `748D06B6A716D2C1A2000E3A5C5F277EA6E978671C18BB4C283F1EF3EA263029` (`44,86 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.305.0.0`, HKLM `17.305.0`.

- **Live 10. 12. 2026 08:07:** Vydána a nainstalována verze **`17.304.0`** (zdroj **`17.305.0`**). Třetí vlna modularizace C# do `partial` tříd: **+108 nových partial souborů** v pásmu `300–399` řádků (`1025 → 1133` C# souborů; souborů `>= 300` řádků `147 → 39`, `>= 400` řádků `18`, `>= 500` řádků `13`). Opraven přilepený `NormalizePathEntry` v `ShellHealthService`, 7 guard skriptů (`build-release.ps1`, `context-menu-shell-guard.ps1`, `themes-hub-guard.ps1`, `update-notifications-lifetime-guard.ps1`, `wallpaper-errors-guard.ps1`, `tools/verify-shell-profile-batch.ps1`, `tools/verify-visual-brand.ps1`) čte zdroje přes `Get-SpankySourceText` a allowlist blokujících volání `HardwareTelemetryBridgeService.Snapshot*` zůstal na celkových `5` (`0` varování v C# i Rustu).
  - **Brána a instalace:** `RELEASE_OK total=112,82s`, `RELEASE_END_TO_END=165,03s`, `QualityTests 43/43`, `CoreTests (Release) 24/24` (plná sada `116/116`), `InstallerUiTests 70`, instalátor `0540C78DF6A1B8CB0A7412FB37BD3FF35F843D4248838318777143DCB1F7A40A` (`44,88 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.304.0.0`, HKLM `17.304.0`.

- **Live 10. 12. 2026 07:54:** Vydána a nainstalována verze **`17.303.0`** (zdroj **`17.304.0`**). Druhá vlna plošné modularizace C# do `partial` tříd: **+86 nových partial souborů** v pásmu `400–499` řádků (`51` v `Services/`, `35` v `MainWindow.*`/`App.*`/`DesktopUpdateNotificationWindow`/`installer/`; `939 → 1025` C# souborů, souborů `>= 400` řádků `104 → 18`). Splitter zapisuje binárně (zachová CRLF), guardy `popup-fallback-diagnostics-guard.ps1`, `ui-holistic-audit.ps1`, `desktop-update-notification-guard.ps1` a `tools/verify-visual-brand.ps1` čtou partialy přes `Get-SpankySourceText`, `SourceArchitectureTests.Navigation_selection_has_a_single_explicit_geometry_pass` omezen na tělo metody (`0` varování v C# i Rustu).
  - **Brána a instalace:** `RELEASE_OK total=97,41s`, `RELEASE_END_TO_END=140,88s`, `QualityTests 43/43`, `CoreTests (Release) 24/24` (plná sada `116/116`), `InstallerUiTests 70`, instalátor `A6CB73E2B29C761A96BB9B8AE0FF572323A58653A54F4E2A6986582730274037` (`44,88 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.303.0.0`, HKLM `17.303.0`.

- **Live 10. 12. 2026 03:32:** Vydána a nainstalována verze **`17.302.0`** (zdroj **`17.303.0`**). Plošná modularizace celé C# aplikace do `partial` tříd: vytvořeno **+70 nových partial souborů** (`869 → 939` C# souborů v `src/` a `installer/`; počet souborů `>= 500` řádků klesl ze **76 na 13**, `-83 %`), přepnuto `ai-automation-contract-audit.ps1`, `tools/verify-native-context.ps1` a kotva `LaunchNormalStartupAsync` v `build-release.ps1` pro partial soubory, v `SourceArchitectureTests.cs` přesměrovány allowlisty na nové partialy bez oslabení jediné assertion (`0` varování v C# i Rustu).
  - **Brána a instalace:** `RELEASE_OK total=101,94s`, `RELEASE_END_TO_END=135,91s`, `QualityTests 43/43`, `CoreTests (Release) 24/24`, `InstallerUiTests 70/70`, instalátor `F4052782B3F289D0A716C30878B468F95B4BA64179D0B627B80DFCE7AC191D6B` (`44,87 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.302.0.0`, HKLM `17.302.0`.

- **Live 10. 12. 2026 03:15:** Vydána a nainstalována verze **`17.301.0`** (zdroj **`17.302.0`**). Sjednocen UTF-8 výstupní helper `write_utf8_buffer` v `Spanky.NativeCore` (bez změny ABI), opraveny 2 Clippy linty v testech AI údržby, obnovena původní sémantika `spanky_ai_candidate_observation_start` v `ai_maintenance/observation.rs` (kredit omezen na `min(60, required - 30)` a zachování `now_kind`) a upraveno 5 statických guardů (`dev-cycle.ps1`, `desktop-update-notification-guard.ps1`, `tools/verify-native-service-actions.ps1`, `verify-network-transition-batch.ps1`, `verify-repair-parallel.ps1`) pro čtení partial souborů přes `Get-SpankySourceText`.
  - **Brána a instalace:** `RELEASE_OK total=107,72s`, `RELEASE_END_TO_END=162,84s`, `QualityTests 43/43`, `CoreTests (Release) 24/24`, `InstallerUiTests 70/70`, instalátor `9AD6D9FE4BF200B73294C1567518E4D13C0FB15BBA3A9605C0ABC4F29C7EEA2B` (`44,87 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.301.0.0`, HKLM `17.301.0`.

- **Live 7. 12. 2026 19:08:** Vydána, nainstalována a na GitHub publikována verze **`17.300.0`** (zdroj **`17.301.0`**). Odebrán Google OAuth a cloudová záloha z AI Runtime UI (`MainWindow.AiSystemRuntime*.cs`, 3 vertikální karty místo 4), výchozí `CloudSyncEnabled = false` a odstraněna živá OAuth/HTTP/DPAPI/Drive komunikace v `GoogleDriveOAuthService.cs` + `AiCloudProfileService.cs` (`0` varování v C# i Rustu).
  - **Brána a instalace:** `RELEASE_OK total=129,51s`, `RELEASE_END_TO_END=180,40s`, `QualityTests 43/43`, `CoreTests (Release) 24/24`, instalátor `15E6E8DB7FC42210FD3DE21CEED5F1F47BD1CA46B988A2C89DB8AB3D7F95A51B` (`44,84 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.300.0.0`, HKLM `17.300.0`, GitHub `v17.300.0`.

- **Live 7. 12. 2026 14:23:** Vydána, nainstalována a na GitHub publikována verze **`17.299.0`** (zdroj **`17.300.0`**). Vlna 15 migrace do `Spanky.NativeCore` (**ABI `0x000D9200` → `0x000D9300`**, `update_rules.rs` bezalokační ověření GitHub release vazby + porovnání .NET verzí pro `AppUpdateService`, `399/399` Rust unit testů, `0` varování).
  - **Brána a instalace:** `RELEASE_OK total=119,01s`, `RELEASE_END_TO_END=170,00s`, `QualityTests 43/43`, `CoreTests 116/116`, instalátor `6447319D4373C317E8BDA1A9737A160D970B5C171F741BCFED50D2E6FCDB69C8` (`44,84 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.299.0.0`, HKLM `17.299.0`, GitHub `v17.299.0`.

- **Live 7. 12. 2026 14:16:** Vydána, nainstalována a na GitHub publikována verze **`17.298.0`** (zdroj **`17.299.0`**). Vlny 13–14 migrace do `Spanky.NativeCore` (**ABI `0x000D9000` → `0x000D9200`**, `upstream_rules.rs` + `repair_diag_rules.rs`, `397/397` Rust unit testů), zero-alloc `write!` v `Spanky.RuntimeHost` (`tray.rs`, `ai_smart.rs`, `41/41` unit testů) a sjednocení zbývajících `int.TryParse` na `CultureInfo.InvariantCulture` (`0` varování v Rustu i C#).
  - **Brána a instalace:** `RELEASE_OK total=130,11s`, `RELEASE_END_TO_END=172,14s`, `QualityTests 43/43`, `CoreTests 116/116`, instalátor `219FF8C8A2BCE01FF3CB11F49E53707F02082068E19523BAC5148C59DE0EA059` (`44,85 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.298.0.0`, HKLM `17.298.0`, GitHub `v17.298.0`.

- **Live 7. 12. 2026 09:54:** Vydána, nainstalována a na GitHub publikována verze **`17.297.0`** (zdroj **`17.298.0`**). Vlny 9–12 migrace C# `Services` do `Spanky.NativeCore` (**ABI `0x000D8C00` → `0x000D9000`**, +20 nových Rust modulů, +167 `extern "C"` FFI exportů napříč 35 službami, `389/389` Rust unit testů, `0` varování v Rustu i C#).
  - **Brána a instalace:** `RELEASE_OK total=126,15s`, `RELEASE_END_TO_END=164,89s`, `QualityTests 43/43`, `CoreTests 116/116`, instalátor `A2E51C9C744D9A31DF09EC89A863A4519030207841F9BEFA830183962846024A` (`44,84 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.297.0.0`, HKLM `17.297.0`, GitHub `v17.297.0`.

- **Live 7. 12. 2026 08:47:** Vydána, nainstalována a na GitHub publikována verze **`17.296.0`** (zdroj **`17.297.0`**). Kompletní migrace převoditelných C# `Services` do `Spanky.NativeCore` (**ABI `0x000D8400` → `0x000D8C00`**, 19 nových Rust modulů, +75 `extern "C"` FFI exportů napříč 25+ službami, `279/279` Rust unit testů, `0` varování v Rustu i C#).
  - **Brána a instalace:** `RELEASE_OK total=117,15s`, `RELEASE_END_TO_END=164,54s`, `QualityTests 43/43`, `CoreTests 116/116`, instalátor `07282D4B1B8852709FFD8DC56AADDE3A14E553E6F2E81EABDC5B96D6C5AE6087` (`44,72 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.296.0.0`, HKLM `17.296.0`, GitHub `v17.296.0`.

- **Live 7. 12. 2026 04:06:** Vydána a na GitHub publikována verze **`17.295.0`** (zdroj **`17.296.0`**; nainstalována zatím ponechána **`17.294.0.0`** pro uživatelský test in-app aktualizace z GitHubu). Do `PerformanceProfilesService.cs` přidáno 5 NVMe APST/NOPPME AC nastavení pod `SUB_DISK` (`Primary/Secondary NVMe Idle Timeout = 0`, `Primary/Secondary NVMe APST latency = 0 ms`, `NVMe NOPPME = Off`) včetně read-back ověření a `IsPowerSettingSupported` ochrany.
  - **Brána:** `RELEASE_OK total=119,12s`, `RELEASE_END_TO_END=166,56s`, `QualityTests 43/43`, `CoreTests 116/116`, instalátor `FDD9AB60355740F13D25E4A5EB35D4F0CDC645B3B218A36B8BA56C8749D4FAA0` (`44,65 MB`).

- **Live 6. 12. 2026 19:48:** Vydána a nainstalována verze **`17.294.0`** (zdroj **`17.295.0`**). Odstraněna poslední 3 varování `CA2201` v `TaskSchedulerComService.Part02.cs` (`Marshal.GetExceptionForHR(...) ?? new InvalidOperationException(...)`) → **`BUILD_WARNINGS=0`** napříč celou C# i Rust solution (`SpankyhoOptimizer`, `SpankyhoOptimizer.Core`, `Spanky.NativeCore`, `Spanky.RuntimeHost`).
  - **Brána a instalace:** `RELEASE_OK total=118,54s`, `RELEASE_END_TO_END=155,70s`, instalátor `E82232205BAE2907A225DEE4C573DF0193DD17672F8103F584AB83DD4D35616F` (`44,64 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.294.0.0`, HKLM `17.294.0`.

- **Live 6. 12. 2026 19:43:** Vydána a nainstalována verze **`17.293.0`** — dokončeno 100 % `CultureInfo.InvariantCulture` číselných `TryParse` v `Services/` (`+43` volání v 7 službách), commit `125c791`, GitHub `v17.293.0`, `origin/main` `3b75d8a`.

- **Live 6. 12. 2026 19:36:** Vydána a nainstalována verze **`17.292.0`** — kompletní dokončení modularizace `native/Spanky.NativeCore/src/lib.rs` (`7 837 → 278` řádků, `-97,2 %`, 8 nových modulů), commit `efecbe8`, GitHub `v17.292.0`, `origin/main` `d702654`.

- **Live 6. 12. 2026 18:11:** Vydána a nainstalována verze **`17.291.0`** — 35 číselných `TryParse` na `CultureInfo.InvariantCulture` (8 služeb), vyčleněn `power_scheme.rs` (`-372` řádků z `lib.rs`), commit `6f086f5`, GitHub `v17.291.0`, `origin/main` `8e849d4`.

- **Live 6. 12. 2026 12:39:** Vydána a nainstalována verze **`17.290.0`** — 100 % statických `[GeneratedRegex]` v `Services`, vyčleněn `pdh_counters.rs` (`-504` řádků z `lib.rs`), commit `1fada12`, GitHub `v17.290.0`, synchronizován `origin/main` (`24ac8eb`).

- **Live 6. 12. 2026 12:23:** Vydána a nainstalována verze **`17.289.0`** — dokončena `ThemeColor(...)` cache a poslední 2 `[GeneratedRegex]` v `MainWindow`, vyčleněny `hid_probe.rs` + `smbios_memory.rs` (`-342` řádků), commit `dc4d0a1`, GitHub `v17.289.0`.

- **Live 6. 12. 2026 12:12:** Vydána a nainstalována verze **`17.288.0`** — posledních 8 statických regexů v `Services` převedeno na `[GeneratedRegex]`, vyčleněn `scm_status.rs` (`-201` řádků z `lib.rs`), commit `a4e7094`, GitHub `v17.288.0`.

- **Live 6. 12. 2026 12:03:** Vydána a nainstalována verze **`17.287.0`** — druhá vlna `[GeneratedRegex]` (22 regexů v `Services`), sdílená `ThemeColor(...)` cache v `OverviewReferenceMeters*.cs` + `TopUpdaterBar.cs`, vyčleněn `cpu_topology.rs` (`-112` řádků), commit `f4a691d`, GitHub `v17.287.0`.

- **Live 6. 12. 2026 08:48:** Vydána a nainstalována verze **`17.286.0`** — `[GeneratedRegex]` v `AppUpdateService`, `GpuDriverService`, `CatalogService`, `PerformanceProfilesService`, vyčleněn `disk_probe.rs` (`-324` řádků), živý profil UI `WS=201,2 MB`, `Priv=136,7 MB`, `Handles=1470`, commit `1489715`, GitHub `v17.286.0`.

- **Live 6. 12. 2026 08:34:** Vydána a nainstalována verze **`17.285.0`** — paralelizace 11 read-only preflight auditů v `build-release.ps1` (`RELEASE_OK total=103,36s`, `RELEASE_END_TO_END=132,77s`, `INSTALL_EXIT=0`).

- **Live 6. 12. 2026 08:23:** Vydána a nainstalována verze **`17.284.0`** — odstranění 8s spánku v `RunThemesPageCacheSmokeAsync` (`250 ms` testovací TTL, produkční 8s TTL beze změny) + early `break` v `DetachedHostCleanupSmoke` (`ui-bundle` `26,46 s → 17,96 s`, `RELEASE_END_TO_END` `131,49 s`, `INSTALL_EXIT=0`).

- **Live 6. 12. 2026 08:06:** Vydána a nainstalována verze **`17.283.0`** — vícejádrový Zstd `PayloadPacker` (`ZSTD_c_nbWorkers`, `1,34 s`, instalátor `44,63 MB`), zrychlení `critical-leak` (`10,52 s → 6,05–6,57 s`, `INSTALL_EXIT=0`).

- **Live 6. 12. 2026 07:41:** Vydána a nainstalována verze **`17.282.0`** — paralelní `RuntimeHost` + `gui-publish` (`app-publish` `69,4 s → 19,6 s`), přímá enumerace mimo `bin`/`obj` (`-15,6 s`), `RELEASE_END_TO_END` `251,20 s → 141,96 s` (`-43,5 %`, `INSTALL_EXIT=0`).

- **Live 6. 12. 2026 07:29:** Vydána a nainstalována verze **`17.281.0`** — globální `lld-link.exe` v `~/.cargo/config.toml`, `lto = "thin"` + `codegen-units = 8`, `--no-restore` u `InstallerUiTests`, 1 průchod `system-cold-render-smoke` (`INSTALL_EXIT=0`).

- **Live 6. 12. 2026 07:22:** Vydána a nainstalována verze **`17.280.0`** — oprava alignment UB (`STORAGE_DEVICE_NUMBER` / `GET_LENGTH_INFORMATION`), **0** produkčních `.unwrap()`/`.expect()` v obou Rust cratech (`NativeCore` 185/185, `RuntimeHost` 41/41), **0** varování v `SpankyhoOptimizer.csproj` (`App.cs` `CA1806`), `DecodePixelWidth=36` v notifikacích (`INSTALL_EXIT=0`).

- **Live 6. 12. 2026 07:03:** Vydána a nainstalována verze **`17.279.0`** — audit a optimalizace Debloateru (`DebloatService`, `InstalledAppService`, `DebloatRowViewModel`, `MainWindow.Debloat`, `appx_inventory.rs`), `RELEASE_OK total=166,08s`, `INSTALL_EXIT=0`.

- **Live 6. 12. 2026 06:28:** Vydána a nainstalována verze **`17.278.0`** — převod `MemoryPressureService` (`memory_pressure.rs`) a `GTweakMemoryPurgeService` (`memory_purge.rs`) do `Spanky.NativeCore` (ABI `0x000D8400`, `INSTALL_EXIT=0`).

- **Live 6. 12. 2026 06:21:** Vydána a nainstalována verze `17.277.0` — odstraněno 8 `.expect(...)` v `adaptive_power/epp.rs` + `runtime.rs`, odstraněn `.unwrap()` v `usb_power.rs`, vyčleněn modul `ai_system_win32.rs` (-231 řádků z `ai_system.rs`; celkem -763 řádků).
- **Live 6. 12. 2026 06:12:** Vydána a nainstalována verze `17.276.0` — odstraněno 8 produkčních `assert!`/`.expect(...)` v `ai_smart.rs` + `power_plan_guard.rs`, vyčleněn modul `ai_system_policy.rs`, 0 varování v `Spankyho.QualityTests`, `ai-system-runtime-items.json` zkompaktován z `272 119 B` na `226 218 B`.
- **Live 6. 12. 2026 05:37 – 06:03:** Vydány a nainstalovány verze `17.273.0` – `17.275.0` — `reload_journal_from_disk`, odblokování potlačených pák Power Planu, zrychlení startu UI (`FirstWindowMs=514 ms`, `WS=194,59 MB`, `Handles=1453`), oprava `perform_service_restore` (`DPS` obnoveno na `RUNNING`), normalizace `\SystemRoot\...` pro 7 ovladačů, kompaktní journal + 120min strukturální cooldown.

## Hotovo

- Vydání `17.304.0` kompletně ověřeno (`BUILD_WARNINGS=0`, `QualityTests 43/43`, `CoreTests 24/24`, `InstallerUiTests 70`, všechny UI/service/full/leak smoke brány) a nainstalováno (`INSTALL_EXIT=0`, SHA-256 `0540C78D…F7A40A`, `44,88 MB`, EXE/DLL/Core/RuntimeHost `17.304.0.0`, HKLM `17.304.0`).

## WORK_PROGRESS

### 17.308.0 — po první vlně rozkladu obřích metod (17.307.0)
- **Aktuální stav:** Zdroj na `17.308.0`, ověřený release `17.307.0` nainstalován (`INSTALL_EXIT=0`, `17.307.0.0`).
- **Provedeno v `17.307.0`:**
  - Rozděleno po členech 6 C# souborů; extrahovány fáze obřích metod v `AiSystemResourceManagerService.Tick.cs`, 5× `App.Cli.*` dispatcherech, `App.Smoke.cs` a Rust `runtime/tick.rs` (`>= 300` C# nyní `26`, Rust `>= 500` jen `latin.rs`) beze změny chování, ABI ani veřejných exportů.
- **Otevřeno:** zbývá `26` C# souborů `>= 300` řádků s obřími metodami (největší `AiSystemResourceManagerService.Services.cs` 662, `CursorCommunityPopup` 638, `FanProfileService.Core` 614, `AdaptivePowerRuntimeService.Tick` 611) pro další vlny extrakcí.
