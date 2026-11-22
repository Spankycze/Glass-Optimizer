## 17.57.0 — 22. 11. 2026, Dávka 42 (bodová čtení dotahují backup a Run inventuru)
- **Žádné nové ABI.** Crate 13.8.0 a `spanky_native_version()=0x000D2D00` beze změny – dávka
  jen zapojuje již vydané exporty a opravuje jejich dekodér na managed straně mostu.
- Bodové čtení: tři místa v `RegistryBackupStore` (dávková capture otevírá managed handle jen
  tehdy, když jádro nemá verdikt; `SaveOriginalAsync`; `IsOriginalStateRestoredAsync`),
  `TweakFactory.Dword` detekce mimo batch scope, capture `AdvancedCenterService`, capture
  `MainWindow.SetStartupDelayAsync` a tři čtecí sondy `AudioEnhancementsTweakService`.
- Celoklíčový snapshot: `WindowsModernizerService.EnumerateStartupRunEntries` jde přes
  `TryReadRegistryKeyValues`, takže Run klíče nepotřebují seznam jmen a následný lookup;
  nepojmenovaná výchozí hodnota se vypouští, protože `GetValueNames()` ji nikdy nevrátí.
- **Oprava dekodéru:** `TryDecodeValue` parsil DWORD a QWORD `int.TryParse`/`long.TryParse`,
  ale jádro píše neznaménkový text – hodnota od 2^31 výš (třeba `0xFFFFFFFF`) spadla na
  no-verdict a přišla o ni celá klíče: `Control Panel\Desktop` s 49 hodnotami se nezrychlila
  vůbec. Teď je to `uint`/`ulong` parse a `unchecked` cast, tedy tutý `Int32`/`Int64`,
  který vrací `RegistryKey`. Odpověď se nemění, mění se jen cesta, která ji dá.
- Měřeno bez eskalace (harness jen čte, do registry nezasahuje): `BACKUP values=354
  differs=0 nativeRefusals=0` s druhy `DWord:168 String:133 MultiString:29 Binary:17
  ExpandString:6 QWord:1`, `ABSENT differs=0` a chybějící klíč shodně `KeyExists=False`,
  `AUDIO endpoints=14 differs=0`, `STARTUPDELAY payloadEqual=True`, `DETECT dwordValues=168
  differs=0 negativeValues=1`, `RUN snapshotRows=8 differs=0` (pořadí i množina),
  `AB_POINT reads=17700 nativeMs=262 managedMs=1431 5,5x`, `AB_SNAPSHOT keys=13
  nativeRows=managedRows=13500 nativeMs=54 managedMs=79 1,5x`.
- Záměrný negativ: `TweakEngine.DetectRegistryHive` zůstává managed – drží jeden handle na
  skupinu cest a dělá k N bodovým lookupům, což je přesně případ, kde bodové čtení prohrává
  (pravidlo dávky 29). Řízená handleem zůstává i writable recheck a read-back po zápisu.
- Ověřeno: CoreTests `116/116`, QualityTests `43/43`, `build-fast.ps1` zelený. Žádný nový
  test, žádné diagnostické UI, žádná živá změna nastavení Windows.
- **Další krok:** `ServiceCatalogService.Scan` a `AppDetectionService.AddFromUninstall`
  potřebují stromový export; QWORD parita má teď jeden reálný čtecí vzorek, zápis do registry
  je ve vývoji pořád zakázaný. **Debloater/GTweak až úplně nakonec.** Před jakýmkoli tvrzením
  o verzi znovu `get-live-project-state.ps1 -AsJson`.

## 17.56.0 — 22. 11. 2026, Dávka 41 (commit níže, registry point-read nativně)
- `GetValueKindSafe` volal `GetValueNames()` – úplnou enumeraci jmen hodnot – jen proto, aby
  zjistil existenci jedné hodnoty; na klíči se 77 hodnotami jsou z toho desítky
  `RegEnumValueW`. Nativní čtení zůstává `RegOpenKeyExW` + jeden `RegQueryValueExW`.
- Řádek drží tatáž gramatiku buněk jako celoklíčový snapshot (`-` absent, `~` prázdná,
  `^` escape, `x` hex, MULTI_SZ spojeno `^Z`), dekoduje se `TryDecodeValue` a nemá se čím
  rozjítd s inventurou. Most volá `CharSet.Unicode` stringy – shoda s ručně pinovanými
  UTF-16 buffry je změřená, ne předpokládaná.
- Wiring: `ReadRuleValue` nad `WindowsDefaultGuardService`, `AiTweakRuntimeService.CaptureAsync`,
  `AiSecurityHardeningService.Read` a `AudioEnhancementsTweakService`.
- Měřeno elevovaně: `PARITY rules=11 mismatch=0`, `SWEEP_TOTAL values=246 mismatch=0`,
  `speedup=2,56x`, `alloc_managed=21707 alloc_native=1800` na sken 11 pravidel.
- No-verdict padá zpátky na managed čtení, takže nedostupný klíč pořád znamená
  `(nezjištěno)` a nikdy se neztotožní se smazanou hodnotou.

## 17.55.0 — 22. 11. 2026, Dávka 40 (commit `1f87ed5`, přepínání úloh nativně)
- `spanky_set_task_enabled_checked` (ABI `0x000D2C00`, crate 13.7.0) převedl `SetEnabled` i
  `SetEnabledBatch` na typované `IRegisteredTask::SetEnabled`: jedno spojení, cache složek,
  sled čtení -> zápis -> read-back, šest verdiktů. Neproběhlý zápis se nevrací a rollback jde
  pozpátku přes nově otevřený objekt. Měřeno: `already=5 applied=0 writes=0`,
  `off/1 -> on/3 -> off/1` s `RESTORED=True`, za studena `native 3 ms` proti `managed 13 ms`.
- **WUA port se změřil a stáhl:** parity `rows=1 mismatch=0`, ale `managed 2130ms` proti
  `native 3485ms`, takže export i wiring šly ven a 17.54.0 se neinstaloval. V `windows 0.62.2`
  není `IUpdateAgentRuleStore` ani `IUpdateList`, proto WUA mutace zůstávají managed.
- Odešly dva mrtvé exporty: `spanky_query_service_state` a
  `spanky_change_service_start_type` (změnu start type produkt zakazuje).

## 17.53.0 — 22. 11. 2026, Dávka 39 (commit `8684816`)
- `spanky_get_task_xml_batch_utf16` (ABI `0x000D2A00`) čte dvojici definic jedním spojením;
  `0x40000001` = „nejsem ochoten posoudit“ -> volající si čte sám, absence zůstává `null`.
- Pět `catch { _available = false; }` ve `RustNativeCore.cs` vypínalo celé jádro; teď se
  odpouští jen `DllNotFound`/`BadImageFormat` a `EntryPointNotFound` vyřadí jeden export.
- Měřeno: `n=33 singleMs=22,52 batchMs=11,44 1,97x`,
  `ABSENCE singleHr=0x80070002 batchHr=0x80070002 same=ok`.

## 17.52.0 — Dávka 38 (`3fa0449`), 17.51.0 — 37 (`48edec5`), 17.50.0 — 36 (`5531bfd`)
- Stav úloh a XML davkou nad `IRegisteredTask` (`tasks=254 nativeMs=184 managedMs=224`,
  `reads=60 mismatch=0`); preflight profilu z GUID (`nativeMs=11 toolMs=41`).
- Dávka 35: `toggle nativeMs=3 toolMs=27`; `RegisterTask` s principálem `ServiceAccount`
  vrací `0x80041318`, proto `powercfg /Create /F` a `pnputil` zůstávají u nástroje.
