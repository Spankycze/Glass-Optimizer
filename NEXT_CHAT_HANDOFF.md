# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~08:20 (Spankyvole):
- **Zdroj 17.50.0** (brána po ověření 17.49.0 automaticky otevřela cyklus),
  **ověřené vydání 17.49.0**, **instalováno 17.49.0.0** (installer SHA
  `27AAECE2442748197ABF9B05F7A068D9CE4FE0642551EE17E4613260283B8014`, 46,88 MB,
  `INSTALLER_EXIT=0`, `RELEASE_OK total=139,08s`, CoreTests `24/24`, `QUALITY 43/43`).
- **Dávka 35 = přepínání a mazání úloh bez procesu, vydáno a nainstalováno** (kód
  `696ab6a`). Export `spanky_set_task_enabled` nad ABI `0x000D2700` píše
  `IRegisteredTask::SetEnabled`, tedy tentýž slot jako `schtasks /Change`; `MutationAbi`
  zůstává `0x000D2600`, aby nová konstanta nevypnula cesty vydané v 17.48.0. Zasazuje pět
  míst ve `WindowsModernizerService.Part02.cs` (dvě mazání, tři enable/disable), vždy s
  read-backem a `schtasks` fallbackem. Elevovaná zkouška:
  `toggle nativeMs=3 toolMs=27`, `systemPrincipal=0x80041318 refused`, `EXIT=0`, obě
  ověřovací úlohy po běhu neexistují.
- **Okamžitý další krok:** dávka 36 – další řízené mutace doložitelné idempotentním
  zápisem (`w32tm`, čtecí `netsh` cesty, flushdns v `GTweakPrivacyBlockService.cs:33`);
  **Debloater/GTweak až úplně nakonec**. Před jakýmkoli tvrzením o verzi znovu
  `get-live-project-state.ps1 -AsJson`.
- **Proč zůstávají nástroje:** `PowerPlanGuardService` (`/Create /F`, `BuildGuardScript`)
  a `StageRunEntryAsync` nemohou na native cestu – `RegisterTask` s principálem
  `ServiceAccount` (`S-1-5-18`) od ne-SYSTEM autora vrací `0x80041318`, což dávka 35
  změřila živou sondou. `pnputil /remove-device` se nepřenáší, protože zásah je nevratný a
  nedá se doložit idempotentním zápisem. Pojmenované mutace záměrně nevstupují do
  `DeleteRegisteredTaskIfPresent` / `RunRegisteredTaskIfAuthorized`, které trvají na tutéž
  rukojeti `IRegisteredTask`.
- `analyzer-regression-gate.ps1` vrací 42 (`current=6549 baseline=3708`, vše AsyncFixer01
  v cizích souborech) – zastaralý baseline vůči ~330 cizím dirty souborům, záměrně
  neaktualizován; `build-release.ps1` ho nekonzumuje.
- Souběžná cizí práce v pracovním stromě (necommitnutá, zachovaná): MMAgent refactor
  ve `WindowsActions.Part02.cs`, `ProfileCacheGate` ve `FanProfileService.cs`,
  `RustNativeCore.Power*` delegace v `AdaptivePowerRuntimeService.*`, native service/CPU
  hunks v `SystemRepairDiagnosticsService.cs`, ~330 dalších souborů a untracked testy.
  `src/SpankyhoOptimizer/Native/Spanky.NativeCore.dll` se jako vždy necommituje.
- Neměnit: čtyři `Never` hodnoty time-off plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v `PerformanceProfilesService`
  i `PowerPlanGuardService.BuildGuardScript`, `src/SpankyhoOptimizer.Core/Contracts.cs`,
  `MainWindow.Workloads.cs`, `HardwareTelemetryBridgeService.Snapshot.cs`, allowlist
  9/116 CoreTests a 43/43 QualityTests, striktní brány. Žádné nové diagnostické UI.
  Debloater/GTweak až úplně nakonec.
