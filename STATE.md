# Spankyho Optimizer — aktuální stav

Sloučený stavový dokument. Kompletní historie verzí je v `CHANGELOG.md`.

## Živý stav

- **Live 6. 12. 2026 12:12:** Vydána a nainstalována verze **`17.288.0`** (zdroj **`17.289.0`**). Dotažení `[GeneratedRegex]` pro posledních 8 statických regexů v `Services` (`PrivilegedProcessRunner`, `WindowsActions.Part02`, `PerformanceProfilesService`) a vyčlenění `native/Spanky.NativeCore/src/scm_status.rs` (`-201` řádků z `lib.rs`, 8B zarovnaný `Vec<u64>` buffer + bezalokační `writeln!`).
  - **Brána a instalace:** `RELEASE_OK total=116,82s`, instalátor `3ABE8D12FD29453B7C19AA0A5BD1EB93EDD9509C17CD24E5BF1F9A0743BAF1EF` (`44,64 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.288.0.0`, HKLM `17.288.0`.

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

- Vydání `17.288.0` kompletně ověřeno, nainstalováno (`INSTALL_EXIT=0`, SHA-256 `3ABE8D12…743BAF1EF`, `44,64 MB`) a publikováno na GitHub jako `v17.288.0`.

## WORK_PROGRESS

### 17.289.0 — po vydání, instalaci a publikaci 17.288.0
- **Aktuální stav:** Zdroj na `17.289.0`, nainstalováno a ověřeno `17.288.0.0` (`INSTALL_EXIT=0`, SHA-256 `3ABE8D12…743BAF1EF`).
- **Provedeno v `17.288.0`:**
  - Posledních 8 pevných regexů v `Services` převedeno na `[GeneratedRegex]` s explicitním timeoutem; vyčleněn modul `native/Spanky.NativeCore/src/scm_status.rs` (`-201` řádků z `lib.rs`, 8B zarovnaný `Vec<u64>` buffer + bezalokační `writeln!`).
- **Otevřeno:** připraveno na další úkoly.
