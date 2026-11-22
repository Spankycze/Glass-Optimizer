## 17.52.0 — 22. 11. 2026, otevřený cyklus (dávka 38)
- Zdroj bumpnut na 17.52.0 po ověření 17.51.0; na této verzi zatím nebylo nic měřeno ani
  vydáno. Plán: zbývající řízené mutace doložitelné idempotentním zápisem (`w32tm`,
  čtecí `netsh` cesty, flushdns v `GTweakPrivacyBlockService.cs:33`); **Debloater/GTweak až
  úplně nakonec**. Před jakýmkoli tvrzením o verzi znovu `get-live-project-state.ps1 -AsJson`.

## 17.51.0 — 22. 11. 2026, Dávka 37 (vydáno a nainstalováno, commit `48edec5`)
- **Preflight aplikace profilu už neračí text nástroje.** Aktivní plán a sadu duplicit
  dosud určovaly dva spawny `/getactivescheme` + `/list`, jejichž výstup parsoval
  fail-closed validátor, a aktivace se potvrzovala třetím spawnem.
  `TryBuildPerformanceApplyPreflightNative()` staví tutéž bilanci z
  `TryGetPowerSchemeSnapshot()` (`PowerEnumerate(ACCESS_SCHEME)` + `PowerReadFriendlyName`);
  `ComposeCleanupPlan()` a `EnsureAppliedPowerScheme()` jsou ortaké pro obě cesty, takže se
  nativní rozhodnutí nemůže rozjížd od nástrojového a testy 204/207 zůstávají beze změny.
  Stejný preflight teď používá i `CleanupDuplicatePowerPlansAsync`; per-delete revalidace
  zůstává u `powercfg`, protože krmí textový validátor se svými vlastními testy.
- ABI beze změny `0x000D2700`, žádný nový Rust kód. Měřeno elevovaně: `NATIVE_PREFLIGHT
  nativeMs=11 toolMs=41 reusable=1 toolReusable=1 parity=ok`, `NATIVE_READBACK active=ok`,
  `SMOKE37_EXIT=0`. Stav stroje po běhu: aktivní `0edf4e96-2df5-46e6-843d-aca5b93e0861`,
  8 schémat, ověřovací úloha neexistuje.
- Brána `RELEASE_OK total=138,48s`, CoreTests `24/24`, `ARCHITECTURE_GATE verified=43/43`,
  installer `332E1A06A91D19B83F65628ADE4860997455EA4D528A9B8CEB713117412564B5` (46,87 MB),
  `INSTALLER_EXIT=0`, `INSTALLED_EXE_VERSION=17.51.0.0`, `UNINSTALL[Glass Optimizer] 17.51.0`,
  native DLL `AA08129D232654D4E0332E229BF6380744AA5937073720E623D81950699F54DF` — táž
  DLL jako u zkoušky, nativní jádro se dávka 37 nedotkla. Bez nového UI, bez nového testu.
- `RUNTIME_HOST_SAFE_RETRY` v bráně je vlastní self-healing cesta (`MSB3030` → rebuild s
  project references); brána končí 0 a `RUNTIME_HOST_VERSION_GUARD_OK` potvrzuje verzi.

## 17.50.0 — 22. 11. 2026, Dávka 36 (vydáno a nainstalováno, commit `5531bfd`)
- **Žádný nový Rust kód, ABI `0x000D2700`.** Aplikační cesty začaly volat exporty z 17.48.0:
  `ListPowerSchemeGuidsAsync` → `TryGetPowerSchemeSnapshot()` (místo dvou `/list` spawnů na
  aplicování), `RestoreBalancedPowerPlanAsync` + AI obnova → `TrySetActivePowerScheme` s
  read-backem `TryGetActivePowerScheme`, `FlushDnsAsync` → `TryFlushDnsCache`.
  `ListPowerSchemeGuidsWithToolAsync` zůstává vědomě A/B baseline; nástroj je fallback.
- `NATIVE_SCHEME_LIST nativeMs=3 toolMs=23 parity=ok`, `NATIVE_SETACTIVE reapplied=ok`
  (důkaz = idempotentní zápis již aktivního GUID), `SMOKE36_EXIT=0`. Zamítnuto po průzkumu:
  firewall read (dvojitá cache), `whoami /groups` (smyslem je elevovaný tok dítěte),
  `AutomaticManagedPagefile` put, `powercfg /aliases`, `schtasks /Create` guardu,
  `pnputil /remove-device`. Brána `RELEASE_OK total=124,32s`, installer
  `D1B854126763F23165488569A9C992675BB9C7A8A0DB5B37B87EDA031B0E9E43`, `InstalledVersion=17.50.0.0`.

## 17.49.0 — 22. 11. 2026, Dávka 35 (vydáno a nainstalováno, commit `696ab6a`)
- `spanky_set_task_enabled` nad ABI `0x000D2700` píše `IRegisteredTask::SetEnabled`, tentýž
  slot jako `schtasks /Change`; pět míst ve `WindowsModernizerService` s read-backem.
  `toggle nativeMs=3 toolMs=27`, `systemPrincipal=0x80041318 refused` — proto zůstávají
  `PowerPlanGuardService` (`/Create /F`), `StageRunEntryAsync` a `pnputil /remove-device` u
  nástroje. Brána `RELEASE_OK total=139,08s`, installer `27AAECE2…B8014`, `17.49.0.0`.

## 17.48.0 — 22. 11. 2026, Dávka 34 (vydáno a nainstalováno, commit `f6205ba`)
- Sedm exportů nad ABI `0x000D2600` (power AC write, duplicate/delete scheme, flush DNS,
  register/delete task, task state) nahradilo devět spawnů; `NATIVE_POWER_AB writes=4
  nativeMs=0 toolMs=89`. `RegisterTask` bere XML jako BSTR s `TASK_LOGON_NONE`, odmítne jen
  `ServiceAccount` (`0x80041318`). Brána `RELEASE_OK total=160,76s`, installer
  `14D6480F12D90B5A8ABF608F81393B1EECA4757BC2CE1E6E02C08BFDE2155162`.
- `analyzer-regression-gate.ps1` vrací 42 (`current=6549 baseline=3708`, vše AsyncFixer01 v
  cizích souborech) — zastaralý baseline vůči ~330 cizím dirty souborům, záměrně
  neaktualizován; `build-release.ps1` ho nekonzumuje.

## 17.47.0 — 22. 11. 2026, Dávka 33 (commit `fe62aaa`)
- Brána `RELEASE_OK total=136,49s`, `QUALITY 43/43`, installer `248E57C5026791B496E2306F243DBA51AE55FB1F9ADC4880A1F42270DFEFC755`, native DLL `3352C110E3813CD2521282FC33B5B3172E3B66218ED4FF571D442C420BB60BC8`. Oprava big-endian FourCC v `raw_smbios_table()` — inventura DIMM se poprvé přečetla, `HARDWARE_IDENTITY_PERSISTENT_HIT ms=36`.

## 17.46.0 — 22. 11. 2026, Dávka 32 (commit `bb827af`)
- Brána `RELEASE_OK total=117,68s`, installer `CAFAD6A68CB6F7D0F248A067515195ADB4FBF358A8E6588D1A24180499626016`. `USB_SELECTIVE_SUSPEND_SMOKE_OK ms=38/39/42` → `ms=11`; last-access s maskou bitu 31, AC index bez `powercfg.exe`. Zamítnuto po měření: `spanky_try_read_power_ac_value_dword`, `powercfg /aliases`, `fsutil 8dot3name`.
