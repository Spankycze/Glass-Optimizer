# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~08:40 (Spankyvole):
- **Zdroj 17.51.0** (brána po ověření 17.50.0 automaticky otevřela cyklus),
  **ověřené vydání 17.50.0**, **instalováno 17.50.0.0** (installer SHA
  `D1B854126763F23165488569A9C992675BB9C7A8A0DB5B37B87EDA031B0E9E43`, 46,87 MB,
  `INSTALLER_EXIT=0`, `RELEASE_OK total=124,32s`, CoreTests `24/24`, `QUALITY 43/43`,
  `UNINSTALL[Glass Optimizer] version=17.50.0`, native DLL
  `AA08129D232654D4E0332E229BF6380744AA5937073720E623D81950699F54DF` = DLL ze zkoušky).
- **Dávka 36 = wiring již vydaných exportů, vydáno a nainstalováno** (kód `5531bfd`, ABI
  beze změny `0x000D2700`, žádný nový Rust kód): inventura schémat
  `TryGetPowerSchemeSnapshot()` místo dvou `powercfg /list` spawnů,
  `RestoreBalancedPowerPlanAsync` + AI obnova aktivují přes `TrySetActivePowerScheme`
  s read-backem, `FlushDnsAsync` přes `TryFlushDnsCache`. Měřeno elevovaně:
  `NATIVE_SCHEME_LIST nativeMs=3 toolMs=23 parity=ok`, `NATIVE_SETACTIVE reapplied=ok`,
  `SMOKE36_EXIT=0`; stroj po běhu nezměněn (8 schémat, ověřovací úlohy neexistují).
- **Okamžitý další krok:** dávka 37 – zbývající řízené mutace doložitelné idempotentním
  zápisem (`w32tm`, čtecí `netsh` cesty, flushdns v `GTweakPrivacyBlockService.cs:33`);
  **Debloater/GTweak až úplně nakonec**. Před jakýmkoli tvrzením o verzi znovu
  `get-live-project-state.ps1 -AsJson`.
- **Recept na částečný commit cizího souboru byl opraven:** filtrovat `git diff -U3` hunky
  je nebezpečné, cizí hunk do 3 řádků od mého se sloučí a vyleze v commitu. Autoritativní
  postup: `git cat-file blob HEAD:<path>` → přesná substituce celého mého regionu (assert
  `count == 1`) → `git hash-object -w` → `git update-index --cacheinfo` v dočasném
  `GIT_INDEX_FILE` → `commit-tree` + `update-ref` → reálný index synchronizovat na
  committing blob, aby worktree zůstal jen cizí.
- **Proč zůstávají nástroje:** `PowerPlanGuardService` (`/Create /F`, `BuildGuardScript`) a
  `StageRunEntryAsync` – `RegisterTask` s principálem `ServiceAccount` vrací `0x80041318`
  (dávka 35 změřila sondou); `pnputil /remove-device` je nevratný; `powercfg /aliases` se
  nedrží v registru; firewall read je dvojitě cachovaný; `whoami /groups` je součástí
  `--winget-user-context-smoke`.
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
