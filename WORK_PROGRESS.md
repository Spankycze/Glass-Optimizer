## 17.60.0 - 22. 11. 2026, Dávka 44 vydaná jako 17.59.0 (korekce davky 43)
- **Korekce:** harness dávky 43 balil každé managed čtení do sondy `GetValueNames()`, což produkce
  u těchto míst nedělá. Přeměřeno skutečnými tvary: `SHAPE_NAMES 9,0x`, `SHAPE_DEEP 1,1x`,
  `SHAPE_CHILD 0,3-0,7x`, `SHAPE_MULTI 0,4x`.
- **Vráceno devět souborů** na `70f546a` (AppDetection, AppTheme, CatalogService.Part02, CursorTheme,
  InputLatency, InterruptLatency, LegacyMultimedia, ShellToolkit, ShortcutAppearance) a helper
  `RustNativeCore.ValueOf`. **Nativní zůstává jen `WriteAheadTransactionService.HasExactAppliedDword`**
  (9,0x, 125,6 ms proti 13,9 ms, klíče se 3, 22 a 77 hodnotami).
- **Pravidlo:** A/B se měří proti kódu, který aplikace volá; bodové čtení jen tam, kde managed
  enumeruje jména, snapshot jen tam, kde volající spotřebuje většinu klíče. Otevřený handle
  transakce se nativně neobchází (`CursorCommunityPackService`, `WallpaperThemeService` zůstávají managed).
- **Release 17.59.0** (commit `b2f7298`): brána `RELEASE_OK total=134,45s`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`, `RELEASE_READONLY_CORE_GATE verified=24/24`;
  kompakt 46,92 MB SHA `4C34DCD4BB4D442D023042354D51AE2863DF524517743603FDD1A8EE58295483`
  (přepočteno nezávisle). Instalováno tichým režimem: `EXE_FILE=17.59.0.0`, `HKLM=17.59.0`,
  `Spanky.NativeCore.dll` nainstalovaná i ve `src/…/Native/` `12683FA6F335AEB301DCEBEC…` - tatéž DLL,
  žádné nové ABI (crate 13.8.0, `spanky_native_version()=0x000D2D00`).
- V bráně znovu ne-fatální `MSB3030` na kopii `SpankyhoOptimizer.Core.dll` v cestě
  `runtime-host-publish`; kompakt se staví bez self-contained hosta (`selfContainedBuilt=false`)
  a brána dokončila `RELEASE_OK` s ověřenými hashi. Sleduje se, nemá se mlčet.
- Žádný nový test, žádné diagnostické UI, žádná živá změna nastavení Windows, čtyři `Never`
  v power plánu nedotčeny.
- **Další krok:** čisté read-only kandidáti dosud nezapojení nezbývají - `GetValueNames()` zůstává
  jen v katalogech GTweak/Debloateru (až úplně nakonec), na handlech transakce
  (`RegistryAtomicSnapshot:81/106`, `StartupManagerService.Part02:159`,
  `CursorCommunityPackService:290`, `WallpaperThemeService:107`) a v již zapojených souborech. Cizí dirty:
  `SystemRepairDiagnosticsService.cs`, `WindowsModernizerService.cs`/`Part03.cs`, `MainWindow.Startup.cs`.
  Před jakýmkoli tvrzením o verzi `get-live-project-state.ps1 -AsJson`.

## 17.57.0 - Dávka 42
- `RegistryBackupStore` (tři místa), `TweakFactory.Dword`, `AdvancedCenterService`,
  `MainWindow.SetStartupDelayAsync`, tři sondy `AudioEnhancementsTweakService` a Run
  inventura: `AB_POINT reads=17700 nativeMs=262 managedMs=1431 5,5x` (tam managed
  enumeruje jména, takže platí), `BACKUP values=354 differs=0`.
- **Oprava dekodéru:** DWORD/QWORD se parsily signed, ale jádro píše neznaménkový text, takže
  hodnota od 2^31 výš (`0xFFFFFFFF`) byla no-verdict a `Control Panel\Desktop` se nezrychlil
  vůbec. Teď `uint`/`ulong` + `unchecked` cast, tedy tutý `Int32`/`Int64` co vrací `RegistryKey`.

## 17.56.0 - 41, 17.55.0 - 40 (`1f87ed5`), 17.54.0, 17.53.0 - 39 (`8684816`), 17.52.0 - 38
(`3fa0449`), 17.51.0 - 37 (`48edec5`), 17.50.0 - 36 (`5531bfd`)
- 41: `spanky_read_registry_value_utf8` (ABI `0x000D2D00`) - bodové čtení místo enumerace jmen,
  2,56x a alloc 21 707 -> 1 800 B; tam managed `GetValueNames()` opravdu byl, takže to platí.
- 40: `spanky_set_task_enabled_checked` (`0x000D2C00`) - `SetEnabled` typovaným COM,
  sled čtení -> zápis -> read-back, 6 verdiktů, 3 ms proti 13 ms. WUA port změřen a stažen
  (2 130 ms proti 3 485 ms, v `windows 0.62.2` chybí `IUpdateAgentRuleStore`).
- 39-36: XML a stav úloh davkou, preflight profilu z GUID, `toggle 3 ms vs 27 ms`.
