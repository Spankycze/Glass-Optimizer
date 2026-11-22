## 17.47.0 — 22. 11. 2026, Dávka 33 (vydáno a nainstalováno, commit `fe62aaa`)
- Brána `RELEASE_OK total=136,49s` (pwsh), `QUALITY 43/43`, `NATIVE_DLL_SYSTEM32_GUARD_OK imports=198 files=31`, `Počet chyb: 0`; installer `248E57C5026791B496E2306F243DBA51AE55FB1F9ADC4880A1F42270DFEFC755` (46,87 MB), `INSTALLER_EXIT=0`, `APP_DLL_FILEVERSION=17.47.0.0`, `EXE=17.47.0+fe62aaa`, `UNINSTALL=17.47.0`, native DLL `3352C110E3813CD2521282FC33B5B3172E3B66218ED4FF571D442C420BB60BC8`.
- Oprava `raw_smbios_table()`: poskytovatel firmware tabulek se značkuje big-endian,
  `from_le_bytes(*b"RSMB")` dal `0x424D5352`, `GetSystemFirmwareTable` odpověděl 0 bez chyby
  a inventura DIMM proto od vydání exportu nikdy nevzešla. Jeden řádek + komentář,
  ABI zůstává `0x000D2500` (žádný nový export, stará knihovna = dosavadní chování).
- Důkazy: Python parser nad týmž blobem = 4 záznamy typu 17; nativní `R` řádky bajtově
  shodné s orákulem (`identical=True`, 2 osazené moduly) za 0,018 ms.
  `--hardware-identity-smoke` exit 0 `freshMs=126 cachedMs=0`; poprvé existuje
  `overview-hardware-identity-v1.json` a `HARDWARE_IDENTITY_PERSISTENT_HIT ms=36`;
  přehled hlásí `16 GB DDR4-3600 • G.SKILL F4-3600C16-8GTZNC • 2×8 GB`.
- Audit čtecích exportů po opravě: `spanky_get_optional_feature_states_utf8` 1946,6 ms
  je cena enumerace `Win32_OptionalFeature` v CIM, ne volání; vrstva už má cache,
  flighty a doplnění neznámých jmen, DISM se nespouští → bez změny.
- Commit `fe62aaa` obsahuje pouze `native/Spanky.NativeCore/src/lib.rs` a `CHANGELOG.md`;
  cizí rozpracované `SystemInfoService.cs`, `ServiceCatalogService.cs` zůstaly necommitnuté.
- Open: Dávka C (mutace) čeká na výslovný souhlas; Debloater/GTweak až úplně nakonec.

## 17.46.0 — 22. 11. 2026, Dávka 32 (vydáno a nainstalováno, commit `bb827af`)
- Brána `RELEASE_OK total=117,68s` (pwsh 7.7), installer `CAFAD6A68CB6F7D0F248A067515195ADB4FBF358A8E6588D1A24180499626016`, `INSTALLER_EXIT=0`, `APP_DLL_FILEVERSION=17.46.0.0`, `EXE=17.46.0+bb827af`, native DLL v Program Files `A8D5B5F67DC31B563FBB3DA140B9D9A3205604E493F3266E374122524C653250`.
- Řízené měření A/B aplikací: `USB_SELECTIVE_SUSPEND_SMOKE_OK ms=38/39/42` (17.45.0) → `ms=11` (17.46.0) při shodné hodnotě `disabled=True`, tedy 3,5x. `STORAGE_CONCURRENCY_SMOKE_OK concurrentMs=100/101` proti bazálním 95-124 ms bez regrese.
- Třetí oprava brány: `native-dll-system32-guard.ps1` volal `[IO.Path]::GetRelativePath` (.NET 6 API), takže pod PowerShell 5.1 selhal `build-release.ps1` kódem 1 uprostřed brány. Nyní `Substring($root.Length+1)`; oba hostitelé dávají `NATIVE_DLL_SYSTEM32_GUARD_OK imports=198 files=31 totalScanned=717`.
- Nový export `spanky_try_read_last_access_mode(mode)` čte `NtfsDisableLastAccessUpdate` a maskuje bit 31, takže 2147483649 nikdy nedojde do UI; bez hodnoty vrací 0 = žádný verdikt. `StorageOptimizationService` je nativně-first pro TRIM i last-access (0,011 ms vs 8,0/8,4 ms za fsutil), `8dot3name` zůstává proces.
- AC index power nastavení se čte přes `spanky_read_ac_power_value_index` plus aktivní schéma ze snapshotu: `GetUsbSelectiveSuspendDisabledAsync` a read-back v `VerifyCurrentPowerOptionAsync` bez `powercfg.exe`, fallback zachován, shoda s `/query` na USB-SUSPEND 0, STANDBYIDLE 0, RTCWAKE 2.
- Zamítnuto po měření: `spanky_try_read_power_ac_value_dword` (`PowerReadACValue` ≡ `PowerReadACValueIndex`), `VerifyPowerValueFallbackAsync` (0× na tomto stroji), `powercfg /aliases`, `fsutil 8dot3name`.
- Souběžná cizí práce: `WindowsActions.Part02.cs` drží MMAgent refactor jiné relace; commit stavěl index z HEAD a nechal ji nedotčenou.
