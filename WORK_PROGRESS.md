## 17.59.0 - 22. 11. 2026, Dávka 43 vydána jako 17.58.0 (detektory a inventury čtou bodově)
- **Release 17.58.0** (commit `a4a1326`): brána `RELEASE_OK total=134,90s`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`, `RELEASE_READONLY_CORE_GATE verified=24/24`,
  kompakt 46,91 MB SHA `1F5D73128D2571FE49D855CFBC4900D78007613FB086DAA31FAEF8E0F13201BA`
  (shoda s manifestem), instalováno tichým režimem: `EXE_FILE=17.58.0.0`,
  `HKLM=17.58.0`, `Spanky.NativeCore.dll` nainstalovaná i ve `src/…/Native/`
  `12683FA6F335AEB301DCEBEC…` - tatéž DLL, nad kterou běžel paritní harness.
- **Žádné nové ABI.** Crate 13.8.0 a `spanky_native_version()=0x000D2D00` beze změny - zapojují
  se jen již vydané `spanky_read_registry_value_utf8` a `spanky_read_registry_key_values_utf8`.
- 11 souborů, 12 read-only míst: `CatalogService.Part02` (detekce ovladače a dva stringové
  tunery), `AppDetectionService.AddFromUninstall`, `ShellToolkitService` (resolver Clinku),
  `AppThemeService` (předvolba a dvě sondy motivu), `ShortcutAppearanceService` (šipka,
  přípona), `InputLatencyService`, `InterruptLatencyService`, `LegacyMultimediaTuningService` a
  `WriteAheadTransactionService.HasExactAppliedDword`. Nový `RustNativeCore.ValueOf(rows, name)`
  vybere jediné jméno ze snapshotu case-insensitivně, takže snapshot stačí na více hodnot.
- Měřeno bez eskalace (harness jen čte, do registry nezasahuje): `UNINSTALL HKLM subkeys=145
  values=435 differsPoint=0 differsSnapshot=0 managedMs=24,5 pointMs=6,2 3,9x`, `HKLM32 166/498
  3,9x`, `HKCU 41/123 3,4x`, `APPLIED_DWORD targets=12 rounds=30 agree=11 differs=0 noVerdict=1
  5,2x`, `WIRED_PARITY points=13 checked=13 noVerdict=0 differs=0 snapshotKeys=4 rows=33`,
  `SERVICES snapshot keys=783 rows=6355 differs=0` a 1 056 hodnot odinstalačních klíčů shodně.
- **Změřené negativity, proto zůstávají ven:** kontrola existence celého klíče nic nezíská -
  `ContextMenuService.ClassicMenuEnabledAt`/`CommandEnabledAt` přes výchozí hodnotu vyšlo
  `ratio=0,8` a oba pokusy jsou revertovány na HEAD. `GetValueKindSafe` není mrtvý, fallback v
  `ReadRuleValue` ho volá; jeho smazání rozbil build a helper je obnoven.
- Záměrně managed: zapisující cesty s read-back ve stejné transakci, `catch` fallbacky, kód
  potřebující skutečný seznam jmen nebo jejich počet, `ServiceCatalogService.Scan` (jen 1,3x a
  cizí dirty soubor) a `TweakEngine.DetectRegistryHive` s jedním handlem na skupinu cest.
- Ověřeno: CoreTests `116/116`, QualityTests `43/43`, striktní brána `RELEASE_OK`. V bráně se
  objeví `MSB3030` na kopii `SpankyhoOptimizer.Core.dll` v cestě `runtime-host-publish`; ta pro
  tento release nic nedává - kompakt se staví bez self-contained hosta (`selfContainedBuilt=false`)
  a brána i tak dokončila `RELEASE_OK` s ověřenými hashi. Je třeba to sledovat, ne to mlčet.
  Žádný nový test, žádné diagnostické UI, žádná živá změna nastavení Windows, čtyři `Never`
  v power plánu nedotčeny.
- **Další krok (dávka 44):** bodová čtení v čistých souborech, které dosud nativní cestu nemají -
  `AiSystemResourceManagerService.Catalog` (ř. 97-121, 383-410, 437-443), `WinhanceUiService`
  (ř. 28-33, 61-62), `PerformanceProfilesService` (ř. 49, 457, 477, 516). Vlastní handle a
  read-back si drží `StartupManagerService.Part03`, existence-only sondy `ContextMenuService`
  (0,8x) a `SystemRepairDiagnosticsService` s `WindowsModernizerService.Part02/03` jsou cizí
  rozpracovaná práce. GTweak/Debloater až úplně nakonec. Před jakýmkoli tvrzením o verzi
  `get-live-project-state.ps1 -AsJson`.

## 17.57.0 - Dávka 42
- `RegistryBackupStore` (three sites), `TweakFactory.Dword`, `AdvancedCenterService`,
  `MainWindow.SetStartupDelayAsync`, tři sondy `AudioEnhancementsTweakService` a inventura Run
  klíčů přešly na bodová/snapshotová čtení: `AB_POINT reads=17700 nativeMs=262 managedMs=1431
  5,5x`, `BACKUP values=354 differs=0`, `RUN snapshotRows=8 differs=0`.
- **Oprava dekodéru:** DWORD/QWORD se parsily signed, ale jádro píše neznaménkový text, takže
  hodnota od 2^31 výš (`0xFFFFFFFF`) byla no-verdict a `Control Panel\Desktop` se nezrychlil
  vůbec. Teď `uint`/`ulong` + `unchecked` cast, tedy tutý `Int32`/`Int64` co vrací `RegistryKey`.

## 17.56.0 - Dávka 41, 17.55.0 - 40 (`1f87ed5`), 17.54.0 - 39/40
- 41: `spanky_read_registry_value_utf8` (ABI `0x000D2D00`, crate 13.8.0) - jedno bodové čtení
  místo enumerace jmen; 41 registry point-read, `SWEEP_TOTAL values=246 mismatch=0`, 2,56x,
  alloc 21 707 -> 1 800 B. Řádek i snapshot sdílejí tutouž gramatiku buněk.
- 40: `spanky_set_task_enabled_checked` (`0x000D2C00`, crate 13.7.0) - `SetEnabled` i batch
  typovaným COM, sled čtení -> zápis -> read-back, 6 verdiktů, studeně 3 ms proti 13 ms.
- **WUA port změřen a stažen:** parity `rows=1 mismatch=0`, ale 2 130 ms proti 3 485 ms;
  v `windows 0.62.2` chybí `IUpdateAgentRuleStore` i `IUpdateList`, takže zůstává managed.
- Odešly dva mrtvé exporty (`spanky_query_service_state`, `spanky_change_service_start_type`).

## 17.53.0 - 39 (`8684816`), 17.52.0 - 38 (`3fa0449`), 17.51.0 - 37 (`48edec5`), 17.50.0 - 36 (`5531bfd`)
- 39: XML dvojic davkou, `0x40000001` = „nehodnotím“; pět `catch { _available = false; }`
  vypínalo celé jádro, teď se odpouští jen `DllNotFound`/`BadImageFormat`.
- 38: stav úloh a XML davkou nad `IRegisteredTask` (`tasks=254 184 ms vs 224 ms`,
  `reads=60 mismatch=0`); 37: preflight profilu z GUID (`11 ms vs 41 ms`);
  36: `toggle nativeMs=3 toolMs=27`, `powercfg /Create /F` a `pnputil` zůstávají u nástroje.
