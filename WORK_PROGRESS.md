## 17.46.0 — 22. 11. 2026, Dávka 32 (vydáno a nainstalováno, commit `bb827af`)
- Brána `RELEASE_OK total=117,68s` (pwsh 7.7), installer `CAFAD6A68CB6F7D0F248A067515195ADB4FBF358A8E6588D1A24180499626016`, `INSTALLER_EXIT=0`, `APP_DLL_FILEVERSION=17.46.0.0`, `EXE=17.46.0+bb827af`, native DLL v Program Files `A8D5B5F67DC31B563FBB3DA140B9D9A3205604E493F3266E374122524C653250`. Live gate: Zdroj 17.47.0 / Ověřené vydání 17.46.0 / Instalováno 17.46.0.0, `DesktopInstallerCount=1`.
- Řízené měření A/B aplikací: `USB_SELECTIVE_SUSPEND_SMOKE_OK ms=38/39/42` (build 17.45.0) → `ms=11` (17.46.0) při shodné hodnotě `disabled=True` a dvou čteních, tedy 3,5x. `STORAGE_CONCURRENCY_SMOKE_OK concurrentMs=100/101` proti bazálním 95-124 ms bez regrese.
- Třetí oprava brány: `native-dll-system32-guard.ps1` volal `[IO.Path]::GetRelativePath` (.NET 6 API), takže pod Windows PowerShell 5.1 selhal `build-release.ps1` s návratovým kódem 1 uprostřed brány. Nyní `Substring($root.Length+1)`; oba hostitelé dávají `NATIVE_DLL_SYSTEM32_GUARD_OK imports=198 files=31 totalScanned=717`.
- Nový export `spanky_try_read_last_access_mode(mode)` (ABI `0x000D2500`) čte
  `NtfsDisableLastAccessUpdate` a maskuje bit 31, takže hodnota 2147483649 se nikdy
  nedostane do UI. Bez uložené hodnoty vrací 0 = žádný verdikt, volající čte fsutil dál.
- `StorageOptimizationService.ReadAsync` je nativně-first pro TRIM i last-access:
  0,011 ms vs 8,0 / 8,4 ms za fsutil dotaz, parita režim=1 ⇔ `DisableLastAccess = 1`
  a enabled=1 ⇔ `NTFS DisableDeleteNotify = 0` měřena ve stejném procesu.
  `8dot3name query C:` zůstává proces (elevace + fakt svazku, registry ho nedrží).
- AC index power nastavení se čte přes již vydané `spanky_read_ac_power_value_index`
  plus aktivní schéma ze snapshotu schémat: `GetUsbSelectiveSuspendDisabledAsync`
  a read-back v `VerifyCurrentPowerOptionAsync` bez `powercfg.exe`, fallback zachován.
  Shoda s `/query` na USB-SUSPEND 0, STANDBYIDLE 0, RTCWAKE 2; mimo schéma rc=2 vs rc=1.
- Zamítnuto po měření: draft export `spanky_try_read_power_ac_value_dword`
  (PowerReadACValue i PowerReadACValueIndex vrací stejná čísla → odstraněn, žádný mrtvý ABI),
  `VerifyPowerValueFallbackAsync` (na tomto stroji nastává 0×, žádný přínos),
  `powercfg /aliases` (aliasy nejsou v registru), `fsutil 8dot3name`.
- `dotnet build -c Release` Počet chyb: 0; `STORAGE_CONCURRENCY_SMOKE_OK concurrentMs=100/101`
  proti bazálním 95-124 ms (3 fsutil dotazy běžely paralelně → stěnový čas téměř stejný,
  úsporou 2 procesy na sondu).
- Souběžná cizí práce: `WindowsActions.Part02.cs` v pracovním stromu drží MMAgent refactor
  jiné relace. Commit obsahuje pouze mé 2 hunks (31 řádků, index z `b32_wa_base.cs`),
  cizí změny zůstaly nedotčené a necommitnuté; snapshot je v `artifacts/.cache/b32_wa_themsmine.cs`.
- Open: Dávka C (mutace) čeká na výslovný souhlas; Debloater/GTweak až úplně nakonec.
- Další read kandidáti: periodický `schtasks /Query /TN` v telemetry snapshotu (chrání
  mutaci SYSTEM úlohy, zatím zamítnuto), `bcdedit /enum`; `netsh int tcp show global`
  zůstává zamítnuté (lokalizovaný výstup).
