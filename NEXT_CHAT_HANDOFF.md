# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~11:05 (Spankyvole):
- **Zdroj 17.56.0**, **ověřené vydání 17.55.0**, **instalováno 17.55.0.0** (installer SHA
  `D81B94EAD46727AAC8B056D30593AE22AA7A848DA0765BC5786486691C448797`, 46,90 MB,
  `INSTALLER_EXIT=0`, `EXE_FILE=17.55.0.0`, `EXE_PRODUCT=17.55.0+af0c201…`,
  `HKLM[SpankyhoOptimizer] Glass Optimizer=17.55.0`, nativní DLL
  `3977A347559C539C…5E97F60B` = táž DLL jako `NATIVE_BUILD_OK` i install;
  `RELEASE_OK total=135,76s`, CoreTests release stage `24/24` + lokálně `116/116`,
  `ARCHITECTURE_GATE verified=43/43`).
- **Dávka 40 = přepínání úloh davkou** (commity `1f87ed5` + `af0c201`, ABI `0x000D2C00`):
  `spanky_set_task_enabled_checked` nad `IRegisteredTask::SetEnabled`, jedno spojení, cache
  složek, šest verdiktů (0 applied, 1 already, 2 missing, 3 refused, 4 unconfirmed,
  5 cancelled, 6 rollback failed). Vrací se jen potvrzený zápis, po prvním odmítnutí se
  zbytek vynechá a změny se řeší pozpátku přes nově otevřený objekt. Text chyby dává
  `Marshal.GetExceptionForHR` → byte shoda s managed cestou. Měřeno: `already=5 applied=0
  writes=0`, `RESTORED=True` (`off/1 → on/3 → off/1`), za studena 3 ms vs 13 ms, zápis
  2+2 ms vs 6+2 ms. Odešly i dva mrtvé exporty (`spanky_query_service_state`,
  `spanky_change_service_start_type`).
- **Zamítnuto po měření (vrací se z 17.54.0 artefaktu, který se proto neinstaloval):**
  WUA čtení ovladačů přes `IUpdateSession`/`IWindowsDriverUpdate`. Parita `rows=1
  mismatch=0` držela, ale `managed_med=2130ms` proti `native_med=3485ms` a první volání
  5,1 s. Důvod zpoždění není prokázaný; binder to není — `GetIDsOfNames` na `DriverClass`,
  `DriverManufacturer`, `DriverVerDate` hází `DISP_E_UNKNOWNNAME` v každém locale.
- **Strop `windows 0.62.2` pro WUA:** neobsahuje `IUpdateAgentRuleStore`
  (`CreateUpdate`/`ImportUpdateWithCachedData`), `IUpdateList`, `IUpdate.DefaultProperties`,
  `IUpdate.SetTitle` ani group methody `IUpdateServiceManager2`
  (`AddServiceToGroup`, `RemoveServiceFromGroup`, `CreateServiceGroup`, `DeleteServiceGroup`,
  `SetServiceGroupExpiration`, `EnumRegisteredServicesEx`). Bez ručně psaných vtabulek se
  WUA cache a skupiny nedají portovat typovaně — ty cesty zůstávají managed. Ověřeno grepem
  `pub struct <Name>_Vtbl` nad zdrojem crateu.
- **Okamžitý další krok (dávka 41):** 36 zbývajících `dynamic` rozcestníků ve
  `TaskSchedulerComService*` (rozhodnout nativní export vs nechat — RIP je typované
  `IRegisteredTask`, které už most má), inventura zbývajících mrtvých exportů mostu
  (pozor na `NativeLibrary.TryGetExport`, grep přes `DllImport` tam nestačí) a
  `WindowsDefaultGuardService` registry smyčky přes už vydaný `TryReadRegistryKeyValues`.
  **Debloater/GTweak funkce až úplně nakonec.** Před jakýmkoli tvrzením o verzi znovu
  `get-live-project-state.ps1 -AsJson`.
- **Recept, který drží commit čistý:** u souboru se cizí prací (`NativeSystemProbeService.
  Part02.cs` nese 163 cizích řádků WMI úklidu) stavět blob z `git cat-file blob HEAD:<path>`
  a filtr `-U3` hunky nepoužívat; pro revert vlastního bloku stačí
  `git update-index --cacheinfo 100644,$(git rev-parse <commit>^:<path>),<path>`.
  `CHANGELOG.md`, `WORK_PROGRESS.md` i handoff jsou CRLF — Python zápis s `newline="\n"` z
  nich udělá LF a diff naskočí na tisíce řádků. Hlavička `WORK_PROGRESS.md` musí být
  `## <SpankyVersion> `, kontroluje ji QualityTests.
- Souběžná cizí práce v pracovním stromě (necommitnutá, zachovaná): WMI úklid v
  `NativeSystemProbeService.Part02.cs`, `GuardScriptLfBytes` cache ve
  `PowerPlanGuardService.cs`, MMAgent refactor v `WindowsActions.Part02.cs`,
  `ProfileCacheGate` ve `FanProfileService.cs`, `RustNativeCore.Power*` delegace v
  `AdaptivePowerRuntimeService.*`, ~330 dalších souborů a untracked testy.
- Neměnit: čtyři `Never` hodnoty time-off plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v `PerformanceProfilesService`
  i `PowerPlanGuardService.BuildGuardScript`, `Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`, allowlist 9/116
  a 43/43, striktní brány. Žádné nové diagnostické UI.
