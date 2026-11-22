## 17.55.0 — 22. 11. 2026, Dávka 40 (přepínání úloh nativně, WUA port zamítnut)
- **Dávka je commit `1f87ed5` + tento úklid.** ABI `0x000D2C00`, crate 13.7.0.
  `spanky_set_task_enabled_checked` převedl `SetEnabled` i `SetEnabledBatch` na typované
  `IRegisteredTask::SetEnabled`: jedno spojení, cache složek, sled čtení -> zápis ->
  read-back, šest verdiktů (0 applied, 1 already, 2 missing, 3 refused, 4 unconfirmed,
  5 cancelled, 6 rollback failed). Zápis, který neproběhl, se nikdy nevrací; confirmation
  selhání používá stejné kritérium jako `TryRestoreTaskStateAfterFailure` a teprve pak
  hlásí „Task Scheduler nepotvrdil požadovaný stav.“ Po první chybě se zbytek vynechá a
  potvrzené změny se vracejí pozpátku přes nově otevřený objekt.
- Měřeno elevovaně ve stejném procesu: idempotentní davka `already=5 applied=0 writes=0`,
  reálný přepnutí+návrat `RESTORED=True` a stav `off/1 -> on/3 -> off/1`, rollback
  `rows=[0:0:0, 1:3:80070002]`, `Task Scheduler úlohu nalezl a změnil.` /
  `nelze najít` je byte shodné s `Marshal.GetExceptionForHR`. Za studena `native 3 ms`
  proti `managed 13 ms`, zápis `2+2 ms` proti `6+2 ms`; v teplé smyčce obě cesty 0-2 ms.
- **WUA port se změřil a stáhl.** `spanky_get_driver_updates_utf8` nad
  `IUpdateSession`/`IWindowsDriverUpdate` dal paritu (`rows=1 mismatch=0`), ale byl
  pomalejší (`managed_med=2130ms` vs `native_med=3485ms`, první volání 5,1 s). Proto
  export, `wua.rs`, wiring i feature `Win32_System_UpdateAgent` šly ven a artefakt
  17.54.0 se neinstaloval. Příčina zpoždění není prokázaná.
- **Odešly dva mrtvé exporty:** `spanky_query_service_state` a
  `spanky_change_service_start_type` (změnu start type produkt zakazuje).
  `spanky_runtime_host_should_run_in_session` mrtvý nebyl - volá ho
  `RuntimeHostNativeSessionPolicy.cs` přes `NativeLibrary.TryGetExport`.
- Ověřeno: CoreTests `116/116`, QualityTests `43/43` (po přejmenování hlavičky),
  `devtools/auto-watch-check.ps1` pass, žádný nový test ani diagnostické UI.
- **Další krok:** 36 zbývajících `dynamic` rozcestníků ve `TaskSchedulerComService*`
  (RIPE: `IUpdateAgentRuleStore`, `IUpdateList` a `IUpdate.DefaultProperties` v
  `windows 0.62.2` nejsou, takže WUA mutace zůstávají managed), inventura mrtvých
  exportů mostu, `WindowsDefaultGuardService` registry smyčky přes `TryReadRegistryKeyValues`.
  **Debloater/GTweak až úplně nakonec.** Před jakýmkoli tvrzením o verzi znovu
  `get-live-project-state.ps1 -AsJson`.

## 17.53.0 — 22. 11. 2026, Dávka 39 (vydáno a nainstalováno, commit `8684816`)
- `spanky_get_task_xml_batch_utf16` (ABI `0x000D2A00`) čte dvojici definic jedním
  spojením (`ReadStatusAsync`, preflight před smazáním, `TryGetConfiguredGuidAsync`,
  úvodní + finální read-back `EnsureAsync`); kontrola bezprostředně před `/F` zůstává
  jednotlivá. `0x40000001` = „nejsem ochoten posoudit“ -> volající si čte sám, absence
  zůstává `null`, jiné odmítnutí letí jako `COMException` se stejným textem v pořadí jmen.
- Pět `catch { _available = false; }` ve `RustNativeCore.cs` vypínalo celé jádro; teď se
  odpouští jen `DllNotFound`/`BadImageFormat` a `EntryPointNotFound` vyřadí jeden export.
- Měřeno: `n=2 1,33x` … `n=33 singleMs=22,52 batchMs=11,44 1,97x`,
  `ABSENCE singleHr=0x80070002 batchHr=0x80070002 same=ok`.
- Brána `RELEASE_OK total=127,54s`, installer
  `452729377ABBF9D659F5A418C4A5CFD39724C3DF32F7644BFA20CE798645FD8B` (46,90 MB),
  `EXE_FILE=17.53.0.0`, `HKLM[Glass Optimizer]=17.53.0`, instalovaná DLL
  `2BA9120611F69260…` = táž jako build i zkouška.

## 17.52.0 — Dávka 38 (commit `3fa0449`), 17.51.0 — 37 (`48edec5`), 17.50.0 — 36 (`5531bfd`)
- Stav úloh a XML davkou nad `IRegisteredTask` (`tasks=254 nativeMs=184 managedMs=224`,
  `reads=60 mismatch=0 1,64x`, `insideSelfDrift=27 outsideSelfDrift=0`); preflight profilu
  z GUID (`nativeMs=11 toolMs=41`); `NATIVE_POWER_DUPLICATE deleteCode=0`.
- Dávka 35: `spanky_set_task_enabled`, `toggle nativeMs=3 toolMs=27`; `RegisterTask` s
  principálem `ServiceAccount` vrací `0x80041318`, proto `powercfg /Create /F` a
  `pnputil /remove-device` zůstávají u nástroje.
- `analyzer-regression-gate.ps1` vrací 42 (`current=6549 baseline=3708`, AsyncFixer01 v
  cizích souborech) — záměrně neaktualizováno, `build-release.ps1` ho nekonzumuje.
