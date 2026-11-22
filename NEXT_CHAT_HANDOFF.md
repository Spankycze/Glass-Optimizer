# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~08:52 (Spankyvole):
- **Zdroj 17.52.0** (brána po ověření 17.51.0 automaticky otevřela cyklus), **ověřené
  vydání 17.51.0**, **instalováno 17.51.0.0** (installer SHA
  `332E1A06A91D19B83F65628ADE4860997455EA4D528A9B8CEB713117412564B5`, 46,87 MB,
  `INSTALLER_EXIT=0`, `RELEASE_OK total=138,48s`, CoreTests `24/24`, `QUALITY 43/43`,
  `UNINSTALL[Glass Optimizer] version=17.51.0`, native DLL
  `AA08129D232654D4E0332E229BF6380744AA5937073720E623D81950699F54DF` = DLL ze zkoušky.
- **Dávka 37 = preflight a read-back aplikační cesty bez textu nástroje, vydáno a
  nainstalováno** (kód `48edec5`, ABI beze změny `0x000D2700`, žádný nový Rust kód):
  `TryBuildPerformanceApplyPreflightNative()` staví bilanci duplicit z
  `TryGetPowerSchemeSnapshot()`, `ComposeCleanupPlan()` a `EnsureAppliedPowerScheme()` jsou
  ortaké pro obě cesty, `CleanupDuplicatePowerPlansAsync` totéž používá. Elevované měření:
  `NATIVE_PREFLIGHT nativeMs=11 toolMs=41 reusable=1 toolReusable=1 parity=ok`,
  `NATIVE_READBACK active=ok`, `SMOKE37_EXIT=0`; stroj po běhu nezměněn (8 schémat,
  aktivní `0edf4e96-2df5-46e6-843d-aca5b93e0861`, ověřovací úloha neexistuje).
- **Okamžitý další krok:** dávka 38 – zbývající řízené mutace doložitelné idempotentním
  zápisem (`w32tm`, čtecí `netsh` cesty, flushdns v `GTweakPrivacyBlockService.cs:33`);
  **Debloater/GTweak až úplně nakonec**. Před jakýmkoli tvrzením o verzi znovu
  `get-live-project-state.ps1 -AsJson`.
- **Proč zůstávají nástroje:** per-delete revalidace
  `EnsureDuplicatePowerPlanDeletionStillSafe` krmí textový validátor s vlastními CoreTests,
  takže syntetický výstup by nebyl doklad; `PowerPlanGuardService` (`/Create /F`,
  `BuildGuardScript`) a `StageRunEntryAsync` – `RegisterTask` s principálem `ServiceAccount`
  vrací `0x80041318` (dávka 35 změřila sondou); `pnputil /remove-device` je nevratný;
  `powercfg /aliases` se v registru nedrží; firewall read je dvojitě cachovaný;
  `whoami /groups` ověřuje elevovaný tok dítěte v `--winget-user-context-smoke`.
- **Recept na částečný commit cizího souboru (opraven v dávce 36):** filtrovat hunky z
  `git diff -U3` je nebezpečné – cizí hunk do 3 řádků od mého se sloučí a vyleze v commitu.
  Držet se `git cat-file blob HEAD:<path>` → přesná substituce celého mého regionu →
  `hash-object -w` → `update-index --cacheinfo` v dočasném `GIT_INDEX_FILE` →
  `commit-tree`/`update-ref` → reálný index synchronizovat na commitnutý blob, aby ve
  worktree zůstala jen cizí práce.
- `analyzer-regression-gate.ps1` vrací 42 (`current=6549 baseline=3708`, vše AsyncFixer01 v
  cizích souborech) – zastaralý baseline vůči ~330 cizím dirty souborům, záměrně
  neaktualizován; `build-release.ps1` ho nekonzumuje. `RUNTIME_HOST_SAFE_RETRY` (MSB3030 →
  rebuild s project references) je self-healing větev, brána končí 0.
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