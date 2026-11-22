## 17.49.0 — 22. 11. 2026, otevřený cyklus (dávka 35)
- Zdroj bumpnut na 17.49.0 po ověření 17.48.0; na této verzi zatím nebylo nic měřeno ani
  vydáno. Plán: další řízené mutace mimo dosud portovaná místa (služby, `w32tm`, `netsh`,
  nastavení firewallu, flushdns v `GTweakPrivacyBlockService`), **Debloater/GTweak až úplně
  nakonec**.

## 17.48.0 — 22. 11. 2026, Dávka 34 (vydáno a nainstalováno, commit `f6205ba`)
- Sedm exportů nad ABI `0x000D2600` (`RuntimePolicyAbi` i `MutationAbi` hlídají most):
  `spanky_write_ac_power_value_index`, `spanky_duplicate_power_scheme`,
  `spanky_delete_power_scheme`, `spanky_flush_dns_cache`, `spanky_register_task_from_xml`,
  `spanky_delete_task`, `spanky_get_task_state`. Napojeno devět míst: aplikační smyčka
  a rollback `PerformanceProfilesService`, `WindowsActions.SetUsbSelectiveSuspendAsync` /
  `SetCurrentPowerOptionAsync`, `AdaptivePowerRuntimeService.SetVerifiedPowerAsync` + refresh,
  dva `ipconfig /flushdns` v `DnsProfileService`, `SystemRepairDiagnosticsService.FlushNetworkLocalAsync`,
  registrace a úklid úlohy agenta v `FanProfileService`, sonda `TaskSchedulerComService.GetEnabled`.
  `powercfg.exe`, `ipconfig.exe`, `schtasks.exe` zůstávají fallback.
- Měřeno elevovaně ve stejném procesu: `NATIVE_POWER_AB writes=4 nativeMs=0 toolMs=89`
  (≈22 ms za spawn, řádově půl sekundy na třicet nastavení). Zkouška
  `--native-power-task-mutation-smoke` skončila `EXIT=0` s
  `NATIVE_TASK_MUTATION_SMOKE register=0x00000000 parity=com read-back=ok deleted=ok` a
  `NATIVE_MUTATION_SMOKE_OK scheme=temporary-deleted dns=flushed task=registered-deleted`.
  Stroj identický: `powercfg /list` bez ověřovacího plánu,
  `schtasks /Query /TN SpankyhoOptimizer-NativeMutationSmoke` = „nelze nalézt uvedený soubor",
  aktivní GUID stejné jako před zkouškou.
- Zjištění ze sondy: `RegisterTask` bere XML jako BSTR včetně `encoding="UTF-16"` a s
  `TASK_LOGON_NONE`, odmítne jen `LogonType: ServiceAccount` od ne-SYSTEM autora
  (`0x80041318`); `Id` jako dětský element je neplatný (`0x80041316`), `id` je atribut.
  Pojmenované mutace záměrně NEJSOU v `DeleteRegisteredTaskIfPresent` /
  `RunRegisteredTaskIfAuthorized` — ty trvají na tutéž rukojeti `IRegisteredTask` pro
  kontrolní XML i zásah. Exporty `spanky_end_task` a `spanky_set_task_enabled` proto
  padly jako mrtvé. Zkouška nehází z `finally` (CA2219).
- Bez nového UI, bez nového testovacího souboru; allowlist 9/116 CoreTests a 43/43
  QualityTests nezměněny. Commit `f6205ba` stal jen vlastní hunks: cizí MMAgent refactor
  v `WindowsActions.Part02.cs`, `ProfileCacheGate` změnu ve `FanProfileService.cs`,
  `RustNativeCore.Power*` delegace v `AdaptivePowerRuntimeService.*` a native service/CPU
  hunks v `SystemRepairDiagnosticsService.cs` zůstaly v pracovním stromě necommitnuté.
- Strict brána pod `pwsh`: `RELEASE_OK total=160,76s`, `QUALITY 43/43`, `Počet chyb: 0`.
  Installer `14D6480F12D90B5A8ABF608F81393B1EECA4757BC2CE1E6E02C08BFDE2155162` (46,88 MB,
  jediná kopie na ploše), `INSTALLER_EXIT=0`, `InstalledVersion=17.48.0.0` (živý gate),
  native DLL v Program Files 653 312 B. Gate automaticky otevřel další cyklus, zdroj je
  nyní `17.49.0`.
- Zjištění k analyzátorům: `analyzer-regression-gate.ps1` skončil 42
  (`current=6549 baseline=3708 new=4166 resolved=1325`); všechny vypsané ANALYZER_NEW jsou
  AsyncFixer01 v souborech, které tato dávka nesáhla, tedy zastaralý baseline vůči ~330
  cizím dirty souborům. `build-release.ps1` tuto bránu nekonzumuje, baseline se záměrně
  neaktualizoval.
- Open: Debloater/GTweak až úplně nakonec; `GTweakPrivacyBlockService.cs:33` flushdns,
  `netsh`, `bcdedit`, `sfc`, `dism`, `winget`, `wevtutil cl`, nastavy firewallu a guard CMD
  skript zůstávají nástrojové.

## 17.47.0 — 22. 11. 2026, Dávka 33 (vydáno a nainstalováno, commit `fe62aaa`)
- Brána `RELEASE_OK total=136,49s` (pwsh), `QUALITY 43/43`, `Počet chyb: 0`; installer `248E57C5026791B496E2306F243DBA51AE55FB1F9ADC4880A1F42270DFEFC755` (46,87 MB), `INSTALLER_EXIT=0`, `APP_DLL_FILEVERSION=17.47.0.0`, `UNINSTALL=17.47.0`, native DLL `3352C110E3813CD2521282FC33B5B3172E3B66218ED4FF571D442C420BB60BC8`.
- Oprava `raw_smbios_table()` (big-endian FourCC) — jeden řádek, ABI `0x000D2500`; inventura DIMM se poprvé přečetla, `HARDWARE_IDENTITY_PERSISTENT_HIT ms=36`. Text v `CHANGELOG.md`.

## 17.46.0 — 22. 11. 2026, Dávka 32 (vydáno a nainstalováno, commit `bb827af`)
- Brána `RELEASE_OK total=117,68s`, installer `CAFAD6A68CB6F7D0F248A067515195ADB4FBF358A8E6588D1A24180499626016`, `APP_DLL_FILEVERSION=17.46.0.0`, native DLL `A8D5B5F67DC31B563FBB3DA140B9D9A3205604E493F3266E374122524C653250`.
- `USB_SELECTIVE_SUSPEND_SMOKE_OK ms=38/39/42` → `ms=11` (3,5x); last-access s maskou bitu 31, AC index power hodnoty bez `powercfg.exe`. Zamítnuto po měření: `spanky_try_read_power_ac_value_dword`, `powercfg /aliases`, `fsutil 8dot3name`. Text v `CHANGELOG.md`.
