## 17.46.0 — 22. 11. 2026, Dávka 32 (read-path, připraveno k bráně)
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
