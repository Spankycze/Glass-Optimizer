# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~11:40 (Spankyvole):
- **Zdroj 17.54.0** (brána po ověření 17.53.0 automaticky otevřela cyklus), **ověřené vydání
  17.53.0**, **instalováno 17.53.0.0** (installer SHA
  `452729377ABBF9D659F5A418C4A5CFD39724C3DF32F7644BFA20CE798645FD8B`, 46,90 MB,
  `INSTALLER_EXIT=0`, `EXE_FILE=17.53.0.0`, `EXE_PRODUCT=17.53.0+8684816…`,
  `HKLM[Glass Optimizer]=17.53.0`, `RELEASE_OK total=127,54s`, CoreTests release stage
  `24/24` a lokálně `116/116`, `ARCHITECTURE_GATE verified=43/43`, instalovaná nativní DLL
  `2BA9120611F69260…` = táž DLL jako build i zkouška; žádné varování brány).
- **Dávka 38 = stav úloh a definice nativní dávkou** (commit `3fa0449`, ABI `0x000D2900`):
  `spanky_get_task_runtime_list` (24B řádky) + `spanky_get_task_xml_utf16` nad typovaným
  `IRegisteredTask`, native-first per-delete revalidace a `TryFlushDnsCache` v GTweak bloku.
  `tasks=254 nativeMs=184 managedMs=224 parity=ok`, `NATIVE_TASK_XML reads=60 mismatch=0
  speedup=1.64x`, `NATIVE_TASK_SELFDRIFT insideSelfDrift=27 outsideSelfDrift=0`.
- **Dávka 39 = dvojice definic přes jedno spojení + four/debug mostu** (commit `8684816`,
  ABI `0x000D2A00`): `spanky_get_task_xml_batch_utf16` s `split_names` a `folder_cache`,
  `0x40000001` = „nejsem ochoten posoudit“ (volající si pro tu jednu cestu čte sám),
  absence zůstává `null`, jiné odmítnutí letí jako `COMException` v pořadí jmen. Zapojeno ve
  `ReadStatusAsync`, preflightu před smazáním, `TryGetConfiguredGuidAsync` a v úvodním +
  finálním read-backu `EnsureAsync`; kontrola bezprostředně před `/F` zůstává jednotlivá.
  Měřeno: `n=2 singleMs=1,17 batchMs=0,88 1,33x parity=ok` … `n=33 1,97x`,
  `ABSENCE singleHr=0x80070002 batchHr=0x80070002 same=ok`.
- **Opravené debugy:** pět `catch { _available = false; }` ve `RustNativeCore.cs`
  (`TryGetActivePowerScheme`, `TrySetActivePowerScheme`, `TryQueryServiceStartType`,
  inventura stavů služeb, inventura zařízení) — benigní výjimka nad jedním payloadem
  vypnula nativní jádro na celý proces. Nativní jádro teď odpouští jen `DllNotFound` /
  `BadImageFormat`; `EntryPointNotFound` vyřadí pouze daný export. Odešly tři exporty bez
  volajícího: `TryQueryServiceState`, `TryChangeServiceStartType`, `TryReadProcessCpuTime`.
- **Okamžitý další krok (dávka 40):** `NativeSystemProbeService.Part02.cs`
  `ReadAvailableDriverUpdates` — late-bound WUA přes `dynamic` + `SafeDynamic`; crate
  `windows 0.62.2` má `Win32::System::UpdateAgent`, chybí jen feature v `Cargo.toml`.
  Dále 36 zbylých `dynamic` rozcestníků v `TaskSchedulerComService*` (managed interop
  rozhraní nelze napsat bez známých IID, takže buď nativní export, nebo nechat), inventura
  mrtvých mostních exportů, a `WindowsDefaultGuardService` registry smyčky přes už vydaný
  `TryReadRegistryKeyValues` (11 pravidel, 4 volání na pravidlo; pozor na to, že empty list
 nerozezná „klíč neexistuje“ od „klíč bez hodnot“ — labels se liší).
  **Debloater/GTweak funkcí až úplně nakonec.** Před jakýmkoli tvrzením o verzi znovu
  `get-live-project-state.ps1 -AsJson`.
- **Proč zůstávají nástroje:** `PowerPlanGuardService` `/Create /F` (`RegisterTask` s
  principálem `ServiceAccount` vrací `0x80041318`, změřeno sondou v dávce 35);
  `pnputil /remove-device` je nevratný; `powercfg /aliases` se v registru nedrží; firewall
  read je dvojitě cachovaný; `whoami /groups` ověřuje elevovaný tok dítěte; `w32tm`/`netsh`
  záporné strany vyžadují živý zásah.
- **Recept, který dvakrát zachránil commit:** cizí hunky se nesmí filtrovat z `git diff -U3`.
  Stavět blob z pracovního souboru přesnou substitucí cizího bloku zpět na verzi z HEAD →
  `git hash-object -w` → `git update-index --cacheinfo` → commit; worktree pak obsahuje jen
  cizí práci. Pozor: `CHANGELOG.md` je CRLF, zápis přes Python s `newline="\n"` z něj udělá
  LF a diff naběhne na 420/408 řádků — psát binárně a převést na CRLF.
- `analyzer-regression-gate.ps1` vrací 42 (`current=6549 baseline=3708`, vše AsyncFixer01 v
  cizích souborech) — zastaralý baseline, záměrně neaktualizován, `build-release.ps1` ho
  nekonzumuje. `RELEASE_HOST_SAFE_RETRY` (MSB3030 → rebuild s project references) je
  self-healing větev, brána končí 0. `devtools/auto-watch-check.ps1` hlásí
  `AUTO_WATCH_SKIPPED noSupportedFileChanges=true` (sáha jen na allowlist 9 souborů) —
  sady je třeba spustit přímo: `dotnet test tools/CoreTests/CoreTests.csproj -c Release`
  (116) a `dotnet test tools/Spankyho.QualityTests/Spankyho.QualityTests.csproj` (43).
- Souběžná cizí práce v pracovním stromě (necommitnutá, zachovaná): `GuardScriptLfBytes`
  cache ve `PowerPlanGuardService.cs` (11/8), MMAgent refactor v `WindowsActions.Part02.cs`,
  `ProfileCacheGate` ve `FanProfileService.cs`, `RustNativeCore.Power*` delegace v
  `AdaptivePowerRuntimeService.*`, ~340 dalších souborů a untracked testy.
  `src/SpankyhoOptimizer/Native/Spanky.NativeCore.dll` se necommituje.
- Neměnit: čtyři `Never` hodnoty time-off plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v `PerformanceProfilesService`
  i `PowerPlanGuardService.BuildGuardScript`, `Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`, allowlist 9/116
  a 43/43, striktní brány. Žádné nové diagnostické UI.
