## 17.50.0 — 22. 11. 2026, otevřený cyklus (dávka 36)
- Zdroj bumpnut na 17.50.0 po ověření 17.49.0; na této verzi zatím nebylo nic měřeno ani
  vydáno. Plán: další řízené mutace, které lze doložit idempotentním zápisem (`w32tm`,
  `netsh` čtecí cesty, flushdns v `GTweakPrivacyBlockService`); **Debloater/GTweak až úplně
  nakonec**.

## 17.49.0 — 22. 11. 2026, Dávka 35 (vydáno a nainstalováno, commit `696ab6a`)
- `spanky_set_task_enabled` nad ABI `0x000D2700` (`MutationAbi` zůstává `0x000D2600`, aby
  nová konstanta nevypnula cesty vydané v 17.48.0) píše `IRegisteredTask::SetEnabled`, tedy
  tentýž slot jako `schtasks /Change`. Zasazuje pět míst ve `WindowsModernizerService`:
  dva `/Delete /F` (pomocí `spanky_delete_task`) a tři `/Change /Disable|/Enable`, vždy s
  read-backem ze TaskCache a `schtasks` fallbackem.
- Měřeno elevovaně ve stejném procesu a buildu: `toggle nativeMs=3 toolMs=27`, celková
  zkouška `NATIVE_TASK_MUTATION_SMOKE register=0x00000000 parity=com read-back=ok
  systemPrincipal=0x80041318 refused toggle nativeMs=3 toolMs=27 deleted=ok` a
  `NATIVE_MUTATION_SMOKE_OK …`, `EXIT=0`. Obě ověřovací úlohy (`-NativeMutationSmoke`,
  `-NativePrincipalProbe`) `schtasks /Query` hlásí jako nenalezené, `powercfg /list` bez plánu.
- Nalezeno a záměrně neportováno: `RegisterTask` s principálem `ServiceAccount`
  (`S-1-5-18`) od ne-SYSTEM autora vrací `0x80041318`, proto `PowerPlanGuardService`
  (`/Create /F`, `BuildGuardScript`) a `StageRunEntryAsync` zůstávají u nástroje;
  `pnputil /remove-device` se nepřenáší, protože je nevratné a nedá se doložit
  idempotentním zápisem. Pojmenované mutace dále nesahají do
  `DeleteRegisteredTaskIfPresent` / `RunRegisteredTaskIfAuthorized` (tutéž rukojeť).
- Brána `RELEASE_OK total=139,08s` (pwsh), CoreTests `24/24`, QualityTests `43/43`,
  installer `27AAECE2442748197ABF9B05F7A068D9CE4FE0642551EE17E4613260283B8014` (46,88 MB),
  `INSTALLER_EXIT=0`, `InstalledVersion=17.49.0.0` a native DLL v Program Files
  `AA08129D232654D4E0332E229BF6380744AA5937073720E623D81950699F54DF` — shodná s DLL, na
  které proběhla zkouška. Bez nového UI, bez nového testovacího souboru.

## 17.48.0 — 22. 11. 2026, Dávka 34 (vydáno a nainstalováno, commit `f6205ba`)
- Sedm exportů nad ABI `0x000D2600` (power AC write, duplicate/delete scheme, flush DNS,
  register/delete task, task state) zasazuje devět míst místo `powercfg` / `ipconfig` /
  `schtasks` spawnů; nástroje zůstávají fallback. `NATIVE_POWER_AB writes=4 nativeMs=0
  toolMs=89` (≈22 ms za spawn), zkouška `EXIT=0` a stroj vrácen do původního stavu.
- `RegisterTask` bere XML jako BSTR včetně `encoding="UTF-16"` a s `TASK_LOGON_NONE`, odmítne
  jen `LogonType: ServiceAccount` od ne-SYSTEM autora (`0x80041318`); `Id` jako dětský element
  je neplatný (`0x80041316`). Exporty `spanky_end_task` a `spanky_set_task_enabled` padly jako
  mrtvé (znovu přidal až dávka 35 s reálným volajícím). Zkouška nehází z `finally` (CA2219).
- Brána `RELEASE_OK total=160,76s`, installer
  `14D6480F12D90B5A8ABF608F81393B1EECA4757BC2CE1E6E02C08BFDE2155162`, `INSTALLER_EXIT=0`,
  `InstalledVersion=17.48.0.0`, native DLL 653 312 B. `analyzer-regression-gate.ps1` vrací 42
  (`current=6549 baseline=3708`, vše AsyncFixer01 v souborech mimo dávku) — zastaralý baseline
  vůči ~330 cizím dirty souborům, záměrně neaktualizován; `build-release.ps1` ho nekonzumuje.
## 17.47.0 — 22. 11. 2026, Dávka 33 (vydáno a nainstalováno, commit `fe62aaa`)
- Brána `RELEASE_OK total=136,49s` (pwsh), `QUALITY 43/43`, `Počet chyb: 0`; installer `248E57C5026791B496E2306F243DBA51AE55FB1F9ADC4880A1F42270DFEFC755` (46,87 MB), `INSTALLER_EXIT=0`, `APP_DLL_FILEVERSION=17.47.0.0`, `UNINSTALL=17.47.0`, native DLL `3352C110E3813CD2521282FC33B5B3172E3B66218ED4FF571D442C420BB60BC8`.
- Oprava `raw_smbios_table()` (big-endian FourCC) — jeden řádek, ABI `0x000D2500`; inventura DIMM se poprvé přečetla, `HARDWARE_IDENTITY_PERSISTENT_HIT ms=36`. Text v `CHANGELOG.md`.

## 17.46.0 — 22. 11. 2026, Dávka 32 (vydáno a nainstalováno, commit `bb827af`)
- Brána `RELEASE_OK total=117,68s`, installer `CAFAD6A68CB6F7D0F248A067515195ADB4FBF358A8E6588D1A24180499626016`, `APP_DLL_FILEVERSION=17.46.0.0`, native DLL `A8D5B5F67DC31B563FBB3DA140B9D9A3205604E493F3266E374122524C653250`.
- `USB_SELECTIVE_SUSPEND_SMOKE_OK ms=38/39/42` → `ms=11` (3,5x); last-access s maskou bitu 31, AC index power hodnoty bez `powercfg.exe`. Zamítnuto po měření: `spanky_try_read_power_ac_value_dword`, `powercfg /aliases`, `fsutil 8dot3name`. Text v `CHANGELOG.md`.
