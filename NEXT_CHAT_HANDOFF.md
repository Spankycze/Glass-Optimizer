# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~07:55 (Spankyvole):
- **Zdroj 17.49.0** (cyklus otevřen a záznam vydání v commitu `0243287`),
  **ověřené vydání 17.48.0**,
  **instalováno 17.48.0.0** (installer SHA
  `14D6480F12D90B5A8ABF608F81393B1EECA4757BC2CE1E6E02C08BFDE2155162`, 46,88 MB,
  `INSTALLER_EXIT=0`, `RELEASE_OK total=160,76s`, `QUALITY 43/43`).
- **Dávka 34 = mutace nativně, vydáno a nainstalováno** (kód `f6205ba`). Sedm exportů nad
  ABI `0x000D2600` (power AC write, duplicate/delete scheme, `DnsFlushResolverCache`,
  register/delete task, task state) zasazuje devět míst místo `powercfg` / `ipconfig` /
  `schtasks` spawnů; nástroje zůstávají fallback. Elevovaná zkouška
  `--native-power-task-mutation-smoke` končí 0 s `NATIVE_POWER_AB writes=4 nativeMs=0
  toolMs=89` a stroj vrací do původního stavu. Detaily v `WORK_PROGRESS.md`.
- **Okamžitý další krok:** dávka 35 – zbytek řízených mutací mimo dosud portovaná místa
  (nastavení firewallu, `netsh`, `w32tm`, služby) a případně `GTweakPrivacyBlockService`
  flushdns; **Debloater/GTweak až úplně nakonec**. Před jakýmkoli tvrzením o verzi znovu
  `get-live-project-state.ps1 -AsJson`.
- `RegisterTask` s XML jako BSTR funguje včetně deklarace `encoding="UTF-16"` a s
  `TASK_LOGON_NONE`; `LogonType: ServiceAccount` od ne-SYSTEM autora dostane `0x80041318`.
  Pojmenované mutace záměrně nebyly vpuštěny do cest, které validují tutéž rukojeť
  `IRegisteredTask` (`DeleteRegisteredTaskIfPresent`, `RunRegisteredTaskIfAuthorized`).
- `analyzer-regression-gate.ps1` vrací 42 (`current=6549 baseline=3708`, vše AsyncFixer01
  v cizích souborech) – zastaralý baseline vůči ~330 cizím dirty souborům, záměrně
  neaktualizován; `build-release.ps1` ho nekonzumuje.
- Souběžná cizí práce v pracovním stromě (necommitnutá, zachovaná): MMAgent refactor
  ve `WindowsActions.Part02.cs`, přesun `ProfileCacheGate` ve `FanProfileService.cs`,
  `RustNativeCore.Power*` delegace v `AdaptivePowerRuntimeService.Runtime.cs` / `.State.cs`,
  native service/CPU hunks v `SystemRepairDiagnosticsService.cs`, ~330 dalších souborů,
  40 smazaných cest a 12 untracked. `src/SpankyhoOptimizer/Native/Spanky.NativeCore.dll`
  se jako vždy necommituje.
- Neměnit: čtyři `Never` hodnoty time-off plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v `PerformanceProfilesService`
  i `PowerPlanGuardService.BuildGuardScript`, `src/SpankyhoOptimizer.Core/Contracts.cs`,
  `MainWindow.Workloads.cs`, `HardwareTelemetryBridgeService.Snapshot.cs`, allowlist
  9/116 CoreTests a 43/43 QualityTests, striktní brány. Debloater/GTweak až úplně nakonec.
