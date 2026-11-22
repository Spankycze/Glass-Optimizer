## 17.65.0 - 22. 11. 2026, Dávka 49-54: vlastní sizing snímku a režim 6; 17.64.0 vydáno a nasazeno
- `spanky_get_named_process_aggregate_utf8` zjišťoval velikost snímku tak, že volal sám
  sebe s nulovým bufferem. S counters to znamená druhou plnou enumeraci procesů, vláken a
  working setů, která se hned zahodí. Teď kreslí rovnou do bufferu a naposledy
  odsouhlasenou délku drží v grow-only `AtomicUsize` hintu: 72,69 -> 37,62 ms (1,93x) při
  shodném výsledku (otisk `208698F5CA29`); crate 13.8.0, ABI `0x000D2D00` beze změny.
- Snapshot má nový režim 6: stejnou podobu záznamu jako režim 3, ale bez system-wide
  projití vláken, které stojí ~26,7 ms. Využívá ho
  `TryGetProcessCpuSnapshot(includeThreadCounts: false)` jen v `AiSystemPerformancePolicy`,
  jež vlákna nikdy nečte: 44,14 -> 11,88 ms (3,72x), 264/264 řádků, jména i stavové flagy
  shodné. `AdaptivePowerRuntimeService.Tick` zůstává na režimu 3.
- Dávka 50 až 52: `.` a `..` se oddělují bez skládání jména souboru (11 527 alokací na
  průchod, 1,04x = pod prahem, tvrdíme jen alokace), PDH buffer GPU se vrací mezi vzorky,
  filtr názvu řadiče porovnává UTF-16 přímo, dva osamocené dokumentační komentáře zmizely.
  `cargo clippy --release` je bez hlášení.
- Dávka 53 je oprava, ne optimalizace: dvojmo zakódovaná čeština v uživatelské hlášce
  `WriteServiceStartType` („Nelze otevřít konfiguraci služby “). `src` jsem prošel
  signaturami pro dvojité kódování i dvojité CR - jiné místo nebylo.
- Změřeno a zamítnuto: držený rodič v `InterruptLatencyService` dal 1,04x při paritě
  13/21/13/5. Držení rodiče platí jen tehdy, když nad jedním handlem visí dost dětí.
- Brána 17.64.0: CoreTests 116/116 (z toho 24/24 read-only politika), QualityTests 43/43,
  `RELEASE_OK total=133,05s`, kompakt 46,92 MB SHA
  `2EB23C97F92092D55742D043D85123D4BCAB2854D54DE2DE84DE46217B86904B`; po instalaci
  `EXE_FILE=17.64.0.0`, `HKLM=17.64.0`,
  `Spanky.NativeCore.dll=01CB60C5DEC703068FF11EA57DC1ABDB8EC67C576E46479234C9810CA7860126`.
  Nezávažné `MSB3030` (`runtime-host-publish`, `selfContainedBuilt=false`) - hlásit.
- Další krok: read-only plocha mimo GTweak/Debloater je vyčerpaná; zbývá dávka 61-63 nad
  `GTweakPortCatalog` (mutace), kterou uživatel nechává úplně nakonec.

## 17.64.0 - Dávka 48: power čtení z drženého rodiče
- Ověření i aplikace power nastavení otevírají `PowerSettings` a
  `PowerSchemes\<guid>` jednou za průchod a jednotlivé listy relativně z drženého rodiče
  (`IsPowerSettingSupported`, `TryReadPlanAcValueFromRegistry`,
  `VerifyPowerValuesBatchAsync`): 26 dvojic 1,87 -> 0,92 ms (2,03x) a 189/189 verdiktů
  existence i `ACSettingIndex` shodných. Záměrně nepoužito: sdružení 16 detekcí menu pod
  6 rodičů dalo 1,61x, ale vyžadovalo by polohovou mapu do 16položkového snapshotu.

## 17.62.0 - Dávka 47, 17.61.0 - 46, 17.60.0 - 45, 17.59.0 - 44
- 47: Store zásada přes bodové čtení (`GTweakPortCatalog.StoreUpdatesTransaction` ze
  čtyř až pěti registračních volání na dvě), syrové verdikty ověřeny.
- 46: audio `FxProperties` z držené kořene (14 endpointů, 0,56/1,14 -> 0,39/0,43 ms =
  méně volání, ne měřitelné zrychlení) a jediná enumerace jmen při obnově; commit `d794cc9`.
- 45: USB `Device Parameters` relativně z již otevřeného rodiče (103 listů, 3,8/5,9 ->
  2,9/3,8 ms = 1,35-1,55x); zápis z read-only rodiče se chová jako plná cesta.
- 44: korekce dávky 43 - A/B se měří proti kódu, který aplikace volá. `SHAPE_NAMES 9,0x`
  ANO, `DEEP 1,1x`, `CHILD 0,3-0,7x`, `MULTI 0,4x` NE; devět souborů zpět na `70f546a`,
  helper `RustNativeCore.ValueOf` pryč, nativní zůstává jen `HasExactAppliedDword`.

## 17.57.0 - 42, 17.56.0 - 41, 17.55.0 - 40, 17.54.0 - 39, 17.53.0 - 38, 17.52.0 - 37, 17.51.0 - 36, 17.50.0 - 35
- 42: point-read do `RegistryBackupStore` (tři místa), `TweakFactory.Dword`,
  `AdvancedCenterService`, `MainWindow.SetStartupDelayAsync` a sondy audio inventury:
  `AB_POINT reads=17700 nativeMs=262 managedMs=1431 5,5x`, `BACKUP values=354 differs=0`.
  **Oprava dekodéru:** DWORD/QWORD se parsily signed, jádro ale píše neznaménkový text -
  hodnota od 2^31 výš byla no-verdict. Nyní `uint`/`ulong` + `unchecked`.
- 41: `spanky_read_registry_value_utf8` (ABI `0x000D2D00`) - bodové čtení místo enumerace
  jmen, 2,56x a alokace 21 707 -> 1 800 B.
- 40: `spanky_set_task_enabled_checked` (`0x000D2C00`) - `SetEnabled` typovaným COM,
  čtení -> zápis -> read-back, 3 ms proti 13 ms. WUA port změřen a stažen (2 130 proti
  3 485 ms, v `windows 0.62.2` chybí `IUpdateAgentRuleStore`).
- 39-35: XML úloh davkou, preflight profilu z GUID, `toggle 3 vs 27 ms`;
  `pnputil /remove-device` a power-plan guard zůstávají nástrojové.
