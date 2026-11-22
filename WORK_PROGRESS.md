## 17.60.0 - 22. 11. 2026, Dávka 45: USB Device Parameters z rodičovského handle
- Inventura (`UsbHidInventoryService.ReadRegistryPowerState`) i mutace
  (`UsbPowerMutationService.DisableDevicePowerSavingLocal`) otevíraly `Device Parameters`
  plnou cestou od `HKLM` pro každé zařízení, i když rodičovský `aKey` už v ruce drží.
  Teď jeden relativní segment: `aKey.OpenSubKey(b + "\\Device Parameters")`.
- Měřeno bez zápisu (3 třídy, 103 listů): plná cesta 3,8 / 5,9 ms, rodičovský handle
  2,9 / 3,8 ms = **1,35x až 1,55x** na průchod. Inventura běží při každém zobrazení sekce
  USB po vypršení TTL, mutace davkově při tweaku. Žádné nové ABI (crate 13.8.0,
  `spanky_native_version()=0x000D2D00`); nativní bodové čtení sem nepatří - tvar
  „otevřít a přečíst tři hodnoty“ je změřen na 0,4x, tedy ztráta.
- **Ověření sémantiky:** writable otevření z read-only parent handle se chová stejně jako
  plná cesta (HKCU `Explorer\Advanced` obě platné, HKLM `Class\{4d36e968-…}\0001` bez
  elevace obě selžou); chybějící cesta vrací `null`, ne výjimku. Kontrola přístupu
  zůstává na `Device Parameters`, read-back po mutaci dělá `GetPowerSnapshotAsync`.
- Commit `8713b81` obsahuje jen mé hunky: `UsbHidInventoryService.cs` má v pracovním
  stromě cizí rozpracovanou konverzi WMI -> NativeCore, která se do indexu nedostala
  (blob z HEAD + substituce, `git hash-object -w` + `git update-index --cacheinfo`).
- Ověřeno: build 17.60.0 bez chyb, CoreTests `116/116`, QualityTests `43/43`.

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
