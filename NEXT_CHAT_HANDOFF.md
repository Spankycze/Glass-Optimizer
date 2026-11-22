# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~09:45 (Spankyvole):
- **Zdroj 17.53.0** (brána po ověření 17.52.0 automaticky otevřela cyklus), **ověřené
  vydání 17.52.0**, **instalováno 17.52.0.0** (installer SHA
  `99963C797EF33EC500EBD8C08F18414DE0614FBD2CD1DBF767B334A71030B095`, 46,88 MB,
  `INSTALLER_EXIT=0`, `HKLM=17.52.0`, `RELEASE_OK total=154,15s`, CoreTests `24/24`,
  `QUALITY 43/43`, native DLL `c1aca27266c1e8d3…` = DLL ze zkoušky; sonda nad instalovaným
  jádrem `INSTALLED_ABI=0x000D2900`, `INSTALLED_RUNTIME_BATCH rc=0`, `INSTALLED_XML chars=1294`).
- **Dávka 38 = stav úloh a jejich definice jednou nativní dávkou, vydáno a nainstalováno**
  (kód `3fa0449`, ABI `0x000D2900`): `spanky_get_task_runtime_list` (24B řádky) a
  `spanky_get_task_xml_utf16` nad typovaným `IRegisteredTask` – `GetRuntimeStates`,
  `GetRuntimeState`, `IsRunning`, `TryGetNextRunTimeUtc`, `TryGetTaskXml` (guard/obnova) už
  neotevírají Scheduler na položku ani nechodí přes `dynamic`. Dále native-first
  per-delete revalidace + `TryDeletePowerScheme` a `TryFlushDnsCache` v GTweak bloku.
  Elevované měření: `tasks=254 nativeMs=184 managedMs=224 parity=ok stable=227 volatile=27`,
  `NATIVE_TASK_XML reads=60 mismatch=0 speedup=1.64x`, `xmlSame=ok lenNative=957 lenCom=957`,
  `NATIVE_POWER_DUPLICATE countBefore=8 countMiddle=9 countAfter=8 deleteCode=0`;
  `NATIVE_TASK_SELFDRIFT insideSelfDrift=27 outsideSelfDrift=0` dokládá, že oněch 27
  rozdílů je volatilita plánu, ne konverze.
- **Opravené chytané pasti:** `DateTime.MinValue.AddDays(1).ToOADate()` padá (kalendářní
  minimum je pod OLE epocou) – `NativeRunTimeUtc` převádí `FromOADate` a práh aplikuje až
  po převodu; `Marshal.PtrToStringUni` bere délku v charakterech, ne bajtech.
- **Okamžitý další krok:** dávka 39 – zbytek cest, které ještě racci text nástroje, a
  mutace doložitelné idempotentním zápisem; **Debloater/GTweak funkcí až úplně nakonec**.
  Před jakýmkoli tvrzením o verzi znovu `get-live-project-state.ps1 -AsJson`.
- **Proč zůstávají nástroje:** `PowerPlanGuardService` (`/Create /F`, `BuildGuardScript`) –
  `RegisterTask` s principálem `ServiceAccount` vrací `0x80041318` (dávka 35 změřila
  sondou); `pnputil /remove-device` je nevratný; `powercfg /aliases` se v registru nedrží;
  firewall read je dvojitě cachovaný; `whoami /groups` ověřuje elevovaný tok dítěte v
  `--winget-user-context-smoke`; `w32tm` a `netsh` záporné strany vyžadují živý zásah.
- **Recept na částečný commit cizího souboru (opraven v dávce 36):** filtrovat hunky z
  `git diff -U3` je nebezpečné – cizí hunk do 3 řádků od mého se sloučí a vyleze v commitu.
  Držet se `git cat-file blob HEAD:<path>` → přesná substituce celého mého regionu →
  `hash-object -w` → `update-index --cacheinfo` v dočasném `GIT_INDEX_FILE` →
  `commit-tree`/`update-ref` → reálný index synchronizovat na commitnutý blob, aby ve
  worktree zůstala jen cizí práce.
- `analyzer-regression-gate.ps1` vrací 42 (`current=6549 baseline=3708`, vše AsyncFixer01 v
  cizích souborech) – zastaralý baseline vůči ~340 cizím dirty souborům, záměrně
  neaktualizován; `build-release.ps1` ho nekonzumuje. `RUNTIME_HOST_SAFE_RETRY` (MSB3030 →
  rebuild s project references) je self-healing větev, brána končí 0. Varování
  `RELEASE_PERFORMANCE_REGRESSION smoke-software-updater` se objevilo i u 17.52.0, cesta se
  dávky 38 nedotkla.
- Souběžná cizí práce v pracovním stromě (necommitnutá, zachovaná): MMAgent refactor
  ve `WindowsActions.Part02.cs`, `ProfileCacheGate` ve `FanProfileService.cs`,
  `RustNativeCore.Power*` delegace v `AdaptivePowerRuntimeService.*`, native service/CPU
  hunks v `SystemRepairDiagnosticsService.cs`, `NetworkInterfaceCountService.cs`, ~340
  dalších souborů a untracked testy. `src/SpankyhoOptimizer/Native/Spanky.NativeCore.dll`
  se jako vždy necommituje.
- Neměnit: čtyři `Never` hodnoty time-off plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v `PerformanceProfilesService`
  i `PowerPlanGuardService.BuildGuardScript`, `src/SpankyhoOptimizer.Core/Contracts.cs`,
  `MainWindow.Workloads.cs`, `HardwareTelemetryBridgeService.Snapshot.cs`, allowlist
  9/116 CoreTests a 43/43 QualityTests, striktní brány. Žádné nové diagnostické UI.
  Debloater/GTweak až úplně nakonec.
