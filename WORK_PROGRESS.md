## 17.42.0 — 21. 11. 2026, Dávka 26 (dokončena): read-back schématu + registry služeb v Rustu; vydáno 17.41.0 a nainstalováno
- Dva horké read-pathy z produkčního logu, ne odhadu: `OVERVIEW_SNAPSHOT_PHASE` `powerMs`
  **3–4 ms** (název schématu pět managed přechodů) a `Microsoft.Win32.Registry` řetězce, které
  opakovaně otevíraly `Services\<name>` pro tutéž službu.
- `spanky_get_active_power_scheme_name_utf8(buffer, capacity)` dělá sizing i value read, trim a
  odmítnutí tab/newline v jednom volání (`NativeCore.GetActivePowerSchemeName()` native-first,
  GUID jako nedotčený fallback); `spanky_read_service_registry_utf8(service, fields, buffer,
  capacity)` otevře klíč jednou a vrací 6 sloupců (`name`, `ImagePath`, `Type`, `Start`,
  `Enum\Count`, `Parameters\ServiceDll`) pro `ReadStartType`, `ReadDriverRegistrySnapshot`,
  `IsWindowsOwnedServiceEntry`, `ReadServiceStartType`.
- **Dva defekty chytil probe, ne kompilátor:** guard `unit <= 0x20` zamítl 235 legálních jmen
  s mezerou (`Steam Client Service`) → `< 0x20`, `0x7f`, separátory, tečky, koncová mezera,
  > 255; a `if`/`else` mezi `Enum` a `Parameters` nikdy nepřečetl `ServiceDll` (`mismatch=219`)
  → dva nezávislé bloky. Na nasazené DLL: **`PARITY checked=783 mismatch=0`** proti `winreg`,
  `ABI=0x000D2000`, `TINY=-19`, traversal i prázdné jméno `-1`, buňky `-` × `~` rozlišené.
- **A/B:** 220 služb `7,09 ms` (medián ze 7) proti `9,26 ms` managed oracle na interop vrstvě;
  v appce `powerMs=1` ve **32 ze 34** vzorků gate. Policy zůstává managed (admission
  kernel-driver cesty, normalizace start hodnot); native řádek se bere jen když odpověděly
  všechny potřebné fieldy, jinak původní managed čtení.
- Ověřeno: `cargo fmt` + `clippy --release --all-targets -- -D warnings` čisté, CoreTests
  **116/116**, QualityTests **43/43**, `build-test.ps1 -Full -Force` → `BUILD_CHECKPOINT_OK
  kind=test-full built=17.41.0` (121,68 s, 41 smoke bez selhání), `criticalNever=4`.
- **Brána:** `RELEASE_OK total=133,75s`, `RELEASE_PERF_HISTORY_OK records=12` bez regression
  flagu, installer SHA-256 `7629D6B1AFBE827D2427720FFCA9136ACF90E207EAD1751DC797D0CDED40A7A8`,
  `INSTALL_EXIT=0`, HKLM `Glass Optimizer 17.41.0`, `APP_VERSION=17.41.0.0`, nainstalovaná native
  DLL `951269BB4E99E0A4350012D7999E996EC761FDD7A9D584182B9BF4709E2694CB` = táž binárka proti níž
  běžel probe i gate. Živý stav: zdroj **17.42.0** / vydání **17.41.0** / instalováno **17.41.0.0**.

## Dávka 25 (17.40.0) — třídně filtrovaná inventura
- `gpuMs` **114–168 ms** z `totalMs` **145–176 ms**, protože `GetGpuNameFast()` bral první
  `Display` řádek z celé inventury (201 zařízení × ~12 syscallů). Nový
  `spanky_get_device_inventory_utf8(class, buffer, capacity)` filtruje už v
  `SetupDiClassGuidsFromNameW`/`SetupDiGetClassDevsW`; produkční log pak `gpuMs=7–9`,
  `totalMs=19–54`. A/B ve stejném buildu: plná **127,86–154,35 ms** proti `Display`
  **2,55–4,57 ms**; `NoSuchClass=-1`, `Display=158`, `DiskDrive=775`, krátký buffer `-159`.
- Kontraktní nástrahy: neznámá třída **neprojde jako chyba** (success s `required = 0` a nulovým
  GUID) → guard, jinak fail-open; a `null` string z C# nikdy není NULL pointer, takže prázdné
  jméno = plná inventura. Allocation helpery: `property_into(..., &mut Vec<u16>)` se scratchem
  volaného, `driver_registry_string` jeden `RegQueryValueExW`, mrtvý wrapper `property()` smazán.
- Brána: `RELEASE_OK 151,32s`, installer `675FCBA170FF5E1F…`, HKLM 17.40.0, native DLL
  `73686529650BFB0B…`, ABI `0x000D1F00`. Varování (neblokující): síťový `smoke-software-updater`
  13,369 ms proti medianu 4,235 ms — dávka se ho nedotkla.

## Dávka 24 (17.39.0) — jednopassová snapshot čtení
- 24 míst + `ReadCimRows` na `TryReadUtf8Snapshot` (null-probe platil celou enumeraci dvakrát):
  **223,41 → 109,07–116,65 ms** A/B ve stejném buildu; SMBIOS/dependents kontrakty nově vracejí
  přesné `-required`; `scm_connect` cache měřena v šumu (248–279 vs 231–290 µs) → nevykazováno.
  Zamítnuto po prověření: bulk `net_adapter_cim`, `GetPresentDevices` zůstává baseline.
  Brána `RELEASE_OK 143,67s`, installer `177A72CAF7C8FC26…`, ABI `0x000D1E00`.

## Předchozí ověřené dávky
- 22 (17.37.0): `src/file_meta.rs` — jeden `CreateFileW` + `GetFileInformationByHandle` pro
  velikost, oba časy i file index (`FILEMETA_MISMATCH=0`, 11 vs 23 ms); `LogTail` s
  `Decoder(flush:false)` (4 580 → 303 B); `RELEASE_OK 130,72s`. 21 (17.36.0): `authenticode.rs`
  (`VERIFY_MISMATCH=0`, 4,43 vs 4,18 ms = rovnost, signer fragment záměrně managed).
  20 (17.35.0): `wmi_events.rs` — jedna procesová subskripce přes `#[implement(IWbemObjectSink)]`,
  `Indicate` jen počítá, přes hranu nejde `VARIANT`/`BSTR`/`IWbemClassObject`.
- 19 (17.34.0): Lian Li tachometr jako jedna native transakce, `nvml.rs` s cooldownem — parita
  1,01 vs 1,98 ms, `rpm_max_delta=0`. 18 (17.33.0): NIC properties TSV, 28/28 řádků `mismatch=0`.
  17 (17.32.0): odkazový řádek + `MediaConnectState`, 113 → 45 ms. 16 (17.31.0): Memory
  Compression, klíčové `CoSetProxyBlanket`. 15–13: `SystemRestore` + `Win32_OptionalFeature`,
  CIM adaptér, BIOS odstraněn. 1–12: `ai_*` moduly, `ai_gates.rs`, inventář disků bez admina,
  .NET 10→11 u 31 csproj.

## Otevřené
- **Read-path port je vyčerpán i po dávce 26.** Zbývající `DllImport` jsou záměrné fallbacky:
  `user32` 106 (okenská volání WinUI), `gdi32` 18 (UI riziko), message pump, tray menu, HID
  feature report a process-wait jsou event-driven — Rust hop tam latenci přidává, ne ubírá.
  Po prověření zamítnuty bulk `net_adapter_cim` a přepis parse TSV; `kernel32`/`pdh`/`setupapi`/
  `hid`/`wintrust` už jsou native-first.
- **Dávka C (mutace, až nakonec):** `CreateRestorePoint`, MMAgent Enable/Disable, binding
  enable/disable, `ApplyRegistryValues` put, pagefile `Win32_ComputerSystem` `Put` — jen s
  read-back a důkazem vratnosti; `advapi32` tokeny/služby patří sem.
- Debloater úplně nakonec; MTU setter bez důkazu persistence neměnit; `error MSB3030`
  (RuntimeHost copy) je prostředí. `--keyboard-activation-smoke` a `--section-tab-smoke`
  závisí na reálném foreground → při selhání ověřit `*-audit.ps1`. Práce dávek 22–26
  **nebyly commity** — worktree obsahuje i nesouvisející rozdělané změny.
