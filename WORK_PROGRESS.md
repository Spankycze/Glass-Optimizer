## 17.56.0 — 22. 11. 2026, Dávka 41 (registry point-read nativně)
- **Dávka je commit níže.** ABI `0x000D2D00`, crate 13.8.0, export
  `spanky_read_registry_value_utf8`.
- `GetValueKindSafe` volal `GetValueNames()` - úplnou enumeraci jmen hodnot - jen proto, aby
  zjistil existenci jedné hodnoty; na klíči se 77 hodnotami jsou z toho desítky
  `RegEnumValueW`. Nativní čtení zůstává `RegOpenKeyExW` + jeden `RegQueryValueExW`, tedy
  dvě volání bez ohledu na velikost klíče.
- Řádek drží tatáž gramatiku buněk jako celoklíčový snapshot (`-` absent, `~` prázdná,
  `^` escape, `x` hex, MULTI_SZ spojeno `^Z`), dekoduje se `TryDecodeValue` a nemá se čím
  rozjítd s inventurou. Most volá `CharSet.Unicode` stringy - shoda s ručně pinovanými
  UTF-16 buffry je změřená, ne předpokládaná.
- Wiring: `ReadRuleValue` nad `WindowsDefaultGuardService` (read-only scan, machine stavy,
  pre-repair read); writable recheck a read-back zůstaly managed, protože jsou vázané na
  handle. Dál `AiTweakRuntimeService.CaptureAsync`, `AiSecurityHardeningService.Read` a
  `AudioEnhancementsTweakService` (ovládací smyčka i snapshot endpointů).
- Měřeno elevovaně ve stejném procesu: `PARITY rules=11 present=6 absent=5 no_verdict=0
  mismatch=0`, `SWEEP_TOTAL values=246 mismatch=0` (bajty proti vydanému celoklíčovému
  exportu, druhy 1/2/3/4/7), `EDGE default_value="1\tFile Folder\n"` a chybějící klíč,
  řídicí znak i jméno nad 16 383 unitů vracejí no-verdict, `MARSHALLED rules=11 differs=0`,
  `median_managed_ms=0,646 median_native_ms=0,253 speedup=2,56x`,
  `alloc_managed=21707 alloc_native=1800` na jeden sken 11 pravidel.
- No-verdict padá zpátky na managed čtení, takže nedostupný klíč pořád znamená
  `(nezjištěno)` a nikdy se neztotožní se smazanou hodnotou.
- Ověřeno: CoreTests `116/116`, QualityTests `43/43` (po přejmenování hlavičky),
  `cargo clippy --release` čistý, žádný nový test ani diagnostické UI.
- **Další krok:** `ServiceCatalogService.Scan` a `AppDetectionService.AddFromUninstall`
  potřebují stromový export (inventorováno, nezahájeno); QWORD zůstává bez parity důkazu,
  protože zápis do registry je ve vývoji zakázán. **Debloater/GTweak až úplně nakonec.**
  Před jakýmkoli tvrzením o verzi znovu `get-live-project-state.ps1 -AsJson`.

## 17.55.0 — 22. 11. 2026, Dávka 40 (commit `1f87ed5`, přepínání úloh nativně)
- `spanky_set_task_enabled_checked` (ABI `0x000D2C00`, crate 13.7.0) převedl `SetEnabled` i
  `SetEnabledBatch` na typované `IRegisteredTask::SetEnabled`: jedno spojení, cache složek,
  sled čtení -> zápis -> read-back, šest verdiktů (0 applied, 1 already, 2 missing,
  3 refused, 4 unconfirmed, 5 cancelled, 6 rollback failed). Neproběhlý zápis se nevrací a
  rollback jde pozpátku přes nově otevřený objekt. Měřeno: `already=5 applied=0 writes=0`,
  `off/1 -> on/3 -> off/1` s `RESTORED=True`, `rows=[0:0:0, 1:3:80070002]`, za studena
  `native 3 ms` proti `managed 13 ms`.
- **WUA port se změřil a stáhl:** `spanky_get_driver_updates_utf8` dal paritu
  (`rows=1 mismatch=0`), ale `managed_med=2130ms` proti `native_med=3485ms`, takže export,
  `wua.rs`, wiring i feature `Win32_System_UpdateAgent` šly ven a 17.54.0 se neinstaloval.
  `IUpdateAgentRuleStore`, `IUpdateList` a `IUpdate.DefaultProperties` v `windows 0.62.2`
  nejsou, proto WUA mutace zůstávají managed.
- Odešly dva mrtvé exporty: `spanky_query_service_state` a
  `spanky_change_service_start_type` (změnu start type produkt zakazuje).

## 17.53.0 — 22. 11. 2026, Dávka 39 (vydáno a nainstalováno, commit `8684816`)
- `spanky_get_task_xml_batch_utf16` (ABI `0x000D2A00`) čte dvojici definic jedním
  spojením (`ReadStatusAsync`, preflight před smazáním, `TryGetConfiguredGuidAsync`,
  úvodní + finální read-back `EnsureAsync`); kontrola bezprostředně před `/F` zůstává
  jednotlivá. `0x40000001` = „nejsem ochoten posoudit“ -> volající si čte sám, absence
  zůstává `null`, jiné odmítnutí letí jako `COMException` se stejným textem v pořadí jmen.
- Pět `catch { _available = false; }` ve `RustNativeCore.cs` vypínalo celé jádro; teď se
  odpouští jen `DllNotFound`/`BadImageFormat` a `EntryPointNotFound` vyřadí jeden export.
- Měřeno: `n=2 1,33x` … `n=33 singleMs=22,52 batchMs=11,44 1,97x`,
  `ABSENCE singleHr=0x80070002 batchHr=0x80070002 same=ok`.
- Brána `RELEASE_OK total=127,54s`, installer
  `452729377ABBF9D659F5A418C4A5CFD39724C3DF32F7644BFA20CE798645FD8B` (46,90 MB),
  `EXE_FILE=17.53.0.0`, `HKLM[Glass Optimizer]=17.53.0`, instalovaná DLL
  `2BA9120611F69260…` = táž jako build i zkouška.

## 17.52.0 — Dávka 38 (commit `3fa0449`), 17.51.0 — 37 (`48edec5`), 17.50.0 — 36 (`5531bfd`)
- Stav úloh a XML davkou nad `IRegisteredTask` (`tasks=254 nativeMs=184 managedMs=224`,
  `reads=60 mismatch=0 1,64x`, `insideSelfDrift=27 outsideSelfDrift=0`); preflight profilu
  z GUID (`nativeMs=11 toolMs=41`); `NATIVE_POWER_DUPLICATE deleteCode=0`.
- Dávka 35: `spanky_set_task_enabled`, `toggle nativeMs=3 toolMs=27`; `RegisterTask` s
  principálem `ServiceAccount` vrací `0x80041318`, proto `powercfg /Create /F` a
  `pnputil /remove-device` zůstávají u nástroje.
- `analyzer-regression-gate.ps1` vrací 42 (`current=6549 baseline=3708`, AsyncFixer01 v
  cizích souborech) — záměrně neaktualizováno, `build-release.ps1` ho nekonzumuje.
