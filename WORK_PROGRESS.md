## 17.64.0 - 22. 11. 2026, Dávka 48: power čtení z drženého rodiče; 17.63.0 vydáno a nasazeno
- `PerformanceProfilesService` otevíral `...\Power\PowerSettings\<sub>\<setting>` a
  `...\Power\User\PowerSchemes\<guid>\<sub>\<setting>` plnou cestou od `HKLM` pro
  každé nastavení zvlášť. `IsPowerSettingSupported`,
  `TryReadPlanAcValueFromRegistry` a `VerifyPowerValuesBatchAsync` berou otevřeného
  rodiče jako parametr a list otevírají relativně; rodič se drží jednou za průchod.
- Read-only harness: `POWER pairs=26 deepMs=1,873 relativeMs=0,921 2,03x` a
  `POWER_PARITY pairs=189 differs=0` (existence i `ACSettingIndex` shodné).
  Neotevřený rodič dává tutéž negaci jako selhané hluboké otevření, chování se
  nemění; žádné nové ABI a žádný zásah do živého plánu.
- Změřeno a záměrně nepoužito: `MENU verbs=16 groups=6 deepMs=0,498
  groupedMs=0,309 1,61x`, `MENU_PARITY same=True` - jen 0,2 ms na čtení, ale
  sdružení by vyžadovalo polohovou mapu do 16položkového snapshotu.
- Brána 17.63.0: 43/43 a 24/24, `RELEASE_OK total=134,68s`, kompakt 46,92 MB SHA
  `54E8F92A10C6DC6571447E6A059347BE2847596FC2DC4BC1C9332D74C9E0CF46`; po instalaci
  `EXE_FILE=17.63.0.0`, `HKLM=17.63.0`, `Spanky.NativeCore.dll` `12683FA6…` beze
  změny. Nezávažné `MSB3030` (`runtime-host-publish`, `selfContainedBuilt=false`).
- Další krok: read-only plocha mimo GTweak/Debloater je vyčerpaná; zbývají mutace
  a nástrojové fallbacky, které už volají jádro.

## 17.62.0 - Dávka 47: Store bodové čtení
- `GTweakPortCatalog.StoreUpdatesTransaction` bral existenci, typ i data z
  `RustNativeCore.TryReadRegistryValue` místo 4 až 5 volání nad otevřeným klíčem;
  syrové verdikty ověřeny (`EnableLUA -> DWord=1`, chybějící klíč -> bez verdiktu).
  Vydáno a nasazeno: brána 136,81 s, SHA `DF987BC151D97C766524706C6BAF6012A827D74E9D5897C2E90BB41F53F878C1`,
  `Installed 17.62.0.0`, `HKLM 17.62.0`.

## 17.61.0 - 22. 11. 2026, Dávka 46: audio z kořene, jednou enumerace při obnově
- `AudioEnhancementsTweakService.EnumerateEndpoints` otevíral `<id>\FxProperties` plnou
  cestou od `HKLM` a `RegistryBackupStore.RestoreOriginalKey` enumeroval dvakrát za
  sebou. Teď relativní otevření z držení kořene a jedny pole jmen (14 endpointů,
  0,56 / 1,14 ms -> 0,39 / 0,43 ms = méně volání, ne měřitelné zrychlení), commit
  `d794cc9`; brána 137,42 s, SHA
  `ED9E269BEA5C5A1EE524462B55F20C6FE4DE56A74FD18CFA1375D196EAFB8806`,
  `InstalledVersion 17.61.0.0`, `HKLM 17.61.0`.

## 17.59.0 - 22. 11. 2026, Dávka 44: korekce dávky 43 podle produkčního měření
- Harness dávky 43 balil každé managed čtení do sondy `GetValueNames()`, což produkce
  u těchto míst nedělá. Přeměřeno skutečnými tvary: `SHAPE_NAMES 9,0x`,
  `SHAPE_DEEP 1,1x`, `SHAPE_CHILD 0,3-0,7x`, `SHAPE_MULTI 0,4x`.
- Vráceno devět souborů na `70f546a` a helper `RustNativeCore.ValueOf`; nativní zůstává jen
  `WriteAheadTransactionService.HasExactAppliedDword` (9,0x, 125,6 ms proti 13,9 ms).
- **Pravidlo:** A/B se měří proti kódu, který aplikace volá; bodové čtení jen tam, kde
  managed enumeruje jména, snapshot jen tam, kde volající spotřebuje většinu klíče.
- Vydáno jako 17.59.0 (commit `b2f7298`): `RELEASE_OK total=134,45s`, brány 43/43 a 24/24,
  kompakt 46,92 MB SHA `4C34DCD4…5483`, instalováno: `EXE_FILE=17.59.0.0`, `HKLM=17.59.0`,
  `Spanky.NativeCore.dll` v Program Files i ve `src/…/Native/` `12683FA6…` - tatéž DLL.
  V bráně ne-fatální `MSB3030` (`runtime-host-publish`, `selfContainedBuilt=false`) - hlásit.
- Záměrně managed: zapisující cesty s read-back ve stejné transakci, `catch` fallbacky,
  kód potřebující skutečný seznam jmen, existence-only sondy (0,8x) a
  `TweakEngine.DetectRegistryHive` s jedním handlem na skupinu cest.
## 17.57.0 - Dávka 42
- Point-read do `RegistryBackupStore` (tři místa), `TweakFactory.Dword`,
  `AdvancedCenterService`, `MainWindow.SetStartupDelayAsync` a sond audio inventury:
  `AB_POINT reads=17700 nativeMs=262 managedMs=1431 5,5x`, `BACKUP values=354 differs=0`.
- **Oprava dekodéru:** DWORD/QWORD se parsily signed, jádro ale píše neznaménkový
  text, takže hodnota od 2^31 výš byla no-verdict. Nyní `uint`/`ulong` + `unchecked`.

## 17.56.0 - 41, 17.55.0 - 40 (`1f87ed5`), 17.54.0, 17.53.0 - 39 (`8684816`), 17.52.0 - 38
(`3fa0449`), 17.51.0 - 37 (`48edec5`), 17.50.0 - 36 (`5531bfd`)
- 41: `spanky_read_registry_value_utf8` (ABI `0x000D2D00`) - bodové čtení místo enumerace jmen,
  2,56x a alloc 21 707 -> 1 800 B; tam managed `GetValueNames()` opravdu byl, takže to platí.
- 40: `spanky_set_task_enabled_checked` (`0x000D2C00`) - `SetEnabled` typovaným COM,
  sled čtení -> zápis -> read-back, 6 verdiktů, 3 ms proti 13 ms. WUA port změřen a stažen
  (2 130 ms proti 3 485 ms, v `windows 0.62.2` chybí `IUpdateAgentRuleStore`).
- 39-36: XML a stav úloh davkou, preflight profilu z GUID, `toggle 3 ms vs 27 ms`.
