## 17.58.0 - 22. 11. 2026, Dávka 43 (detektory a inventury čtou bodově)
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
- Ověřeno: CoreTests `116/116`, QualityTests `43/43`, build 0 chyb. Žádný nový test, žádné
  diagnostické UI, žádná živá změna nastavení Windows, čtyři `Never` v power plánu nedotčeny.
- **Další krok:** `SystemRepairDiagnosticsService`, `WindowsFeatureStateService`,
  `MainWindow.SectionCore` a `WindowsModernizerService.Part03` jsou cizí rozpracovaná práce;
  GTweak/Debloater až úplně nakonec. Před jakýmkoli tvrzením o verzi `get-live-project-state.ps1 -AsJson`.

## 17.57.0 - Dávka 42 (commit níže, backup a Run inventura čtou bodově)
- Tři místa `RegistryBackupStore` (`SaveOriginalBatchAsync`, `SaveOriginalAsync`,
  `IsOriginalStateRestoredAsync`) potřebovala zjistit existenci, typ a hodnotu - a
  `GetValueNames()` na to vydala 80 `RegEnumValueW` pro jednu zálohu. Stejný vzorek: `TweakFactory.Dword` mimo
  batch scope, capture `AdvancedCenterService`, `MainWindow.SetStartupDelayAsync`, tři sondy
  `AudioEnhancementsTweakService` a inventura Run klíčů přes snapshot.
- **Oprava dekodéru:** DWORD a QWORD se parsily `int.TryParse`/`long.TryParse`, jenže jádro
  píše neznaménkový text - hodnota od 2^31 výš (`0xFFFFFFFF`) spadla na no-verdict a přišla o
  ni celá klíče, `Control Panel\Desktop` s 49 hodnotami se nezrychlil vůbec. Teď `uint`/`ulong`
  s `unchecked` covem, tedy tutý `Int32`/`Int64`, co vrací `RegistryKey`.
- Měřeno: `BACKUP values=354 differs=0 nativeRefusals=0` (DWord:168 String:133 MultiString:29
  Binary:17 ExpandString:6 QWord:1), `AUDIO endpoints=14 differs=0`, `DETECT dwordValues=168
  differs=0`, `RUN snapshotRows=8 differs=0`, `AB_POINT reads=17700 nativeMs=262 managedMs=1431
  5,5x`, `AB_SNAPSHOT keys=13 rows=13500 nativeMs=54 managedMs=79 1,5x`. CoreTests 116/116,
  QualityTests 43/43.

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
