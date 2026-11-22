## 17.51.0 — 22. 11. 2026, otevřený cyklus (dávka 37)
- Zdroj bumpnut na 17.51.0 po ověření 17.50.0; na této verzi zatím nebylo nic měřeno ani
  vydáno. Plán: další řízené mutace doložitelné idempotentním zápisem (`w32tm /resync`
  čtecí pár, `netsh` čtecí cesty, flushdns i v `GTweakPrivacyBlockService.cs:33`);
  **Debloater/GTweak až úplně nakonec**. Před jakýmkoli tvrzením o verzi znovu
  `get-live-project-state.ps1 -AsJson`.

## 17.50.0 — 22. 11. 2026, Dávka 36 (vydáno a nainstalováno, commit `5531bfd`)
- **Žádný nový Rust kód, ABI beze změny `0x000D2700`.** Aplikační cesty konečně volají
  exporty vydané v 17.48.0: `ListPowerSchemeGuidsAsync` přešel na
  `RustNativeCore.TryGetPowerSchemeSnapshot()` (jedno `PowerEnumerate(ACCESS_SCHEME)` místo
  dvou spawnů `powercfg /list` na každé aplicování), `RestoreBalancedPowerPlanAsync` a AI
  obnova v `AdaptivePowerRuntimeService.Runtime.cs` aktivují přes `TrySetActivePowerScheme`
  s read-backem `TryGetActivePowerScheme`, `FlushDnsAsync` volá `TryFlushDnsCache` místo
  `ipconfig.exe`. Nástrojové cesty zůstávají fallback pro starší jádro i odmítnuté volání;
  nová `ListPowerSchemeGuidsWithToolAsync` je vědomě A/B baseline.
- Měřeno elevovaně ve stejném procesu a buildu: `NATIVE_SCHEME_LIST nativeMs=3 toolMs=23
  schemes=9 toolSchemes=9 parity=ok`, `NATIVE_SETACTIVE reapplied=ok`,
  `NATIVE_POWER_AB writes=4 nativeMs=0 toolMs=71`, `SMOKE36_EXIT=0`. Parita inventury je
  tvrdá (liší-li se, zkouška hází), důkaz aktivace je idempotentní zápis již aktivního
  GUID. Po běhu: aktivní plán `0edf4e96-2df5-46e6-843d-aca5b93e0861`, 8 schémat, obě
  ověřovací úlohy neexistují.
- Zamítnuto po průzkumu (neopakovat): firewall read je dvojitě cachovaný (session +
  machine-stable), `whoami /groups` ověřuje ten elevovaný tok dítěte uvnitř
  `--winget-user-context-smoke`, `AutomaticManagedPagefile` put má rizickou semantiku,
  `powercfg /aliases` a textové validátory zůstávají z důvodů po dávce 32,
  `schtasks /Create` guardu a `pnputil /remove-device` z důvodů z dávky 35.
- Brána `RELEASE_OK total=124,32s`, CoreTests `24/24`, `RELEASE_SOURCE_ARCHITECTURE_GATE
  verified=43/43`, installer
  `D1B854126763F23165488569A9C992675BB9C7A8A0DB5B37B87EDA031B0E9E43` (46,87 MB),
  `INSTALLER_EXIT=0`, `INSTALLED_EXE_VERSION=17.50.0.0`, `UNINSTALL[Glass Optimizer]
  version=17.50.0`, native DLL `AA08129D232654D4E0332E229BF6380744AA5937073720E623D81950699F54DF`
  — shodná s DLL, na které proběhla zkouška. Bez nového UI, bez nového testovacího souboru.
  `RUNTIME_HOST_SAFE_RETRY` v bráně je vlastní self-healing cesta (MSB3030 → rebuild s project
  references), brána končí 0.

## 17.49.0 — 22. 11. 2026, Dávka 35 (vydáno a nainstalováno, commit `696ab6a`)
- `spanky_set_task_enabled` nad ABI `0x000D2700` (`MutationAbi` zůstává `0x000D2600`) píše
  `IRegisteredTask::SetEnabled`, tentýž slot jako `schtasks /Change`; zasazuje pět míst ve
  `WindowsModernizerService` s read-backem a `schtasks` fallbackem.
- `toggle nativeMs=3 toolMs=27`, `systemPrincipal=0x80041318 refused`, `EXIT=0`. Proto
  zůstávají `PowerPlanGuardService` (`/Create /F`, `BuildGuardScript`), `StageRunEntryAsync`
  a `pnputil /remove-device` u nástroje.
- Brána `RELEASE_OK total=139,08s`, installer `27AAECE2442748197ABF9B05F7A068D9CE4FE0642551EE17E4613260283B8014`,
  `InstalledVersion=17.49.0.0`, native DLL stejná `AA08129D…699F54DF`.

## 17.48.0 — 22. 11. 2026, Dávka 34 (vydáno a nainstalováno, commit `f6205ba`)
- Sedm exportů nad ABI `0x000D2600` (power AC write, duplicate/delete scheme, flush DNS,
  register/delete task, task state) nahradilo devět spawnů; `NATIVE_POWER_AB writes=4
  nativeMs=0 toolMs=89`. `RegisterTask` bere XML jako BSTR s `TASK_LOGON_NONE`, odmítne jen
  `ServiceAccount` (`0x80041318`); `Id` jako dětský element je neplatný (`0x80041316`).
- Brána `RELEASE_OK total=160,76s`, installer `14D6480F12D90B5A8ABF608F81393B1EECA4757BC2CE1E6E02C08BFDE2155162`,
  `InstalledVersion=17.48.0.0`. `analyzer-regression-gate.ps1` vrací 42 (`current=6549
  baseline=3708`, vše AsyncFixer01 v cizích souborech) — zastaralý baseline vůči ~330 cizím
  dirty souborům, záměrně neaktualizován; `build-release.ps1` ho nekonzumuje.

## 17.47.0 — 22. 11. 2026, Dávka 33 (vydáno a nainstalováno, commit `fe62aaa`)
- Brána `RELEASE_OK total=136,49s`, `QUALITY 43/43`, `Počet chyb: 0`; installer `248E57C5026791B496E2306F243DBA51AE55FB1F9ADC4880A1F42270DFEFC755`, `INSTALLER_EXIT=0`, `APP_DLL_FILEVERSION=17.47.0.0`, native DLL `3352C110E3813CD2521282FC33B5B3172E3B66218ED4FF571D442C420BB60BC8`.
- Oprava `raw_smbios_table()` (big-endian FourCC) — jeden řádek, ABI `0x000D2500`; inventura DIMM se poprvé přečetla, `HARDWARE_IDENTITY_PERSISTENT_HIT ms=36`. Text v `CHANGELOG.md`.

## 17.46.0 — 22. 11. 2026, Dávka 32 (vydáno a nainstalováno, commit `bb827af`)
- Brána `RELEASE_OK total=117,68s`, installer `CAFAD6A68CB6F7D0F248A067515195ADB4FBF358A8E6588D1A24180499626016`, `APP_DLL_FILEVERSION=17.46.0.0`, native DLL `A8D5B5F67DC31B563FBB3DA140B9D9A3205604E493F3266E374122524C653250`.
- `USB_SELECTIVE_SUSPEND_SMOKE_OK ms=38/39/42` → `ms=11` (3,5x); last-access s maskou bitu 31, AC index power hodnoty bez `powercfg.exe`. Zamítnuto po měření: `spanky_try_read_power_ac_value_dword`, `powercfg /aliases`, `fsutil 8dot3name`. Text v `CHANGELOG.md`.
