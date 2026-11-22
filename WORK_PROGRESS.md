## 17.62.0 - 22. 11. 2026, Dávka 46 vydána jako 17.61.0 a nasazena
- Striktní brána: `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
  `RELEASE_READONLY_CORE_GATE verified=24/24`, `COMPACT_INSTALLER_OK version=17.61.0
  sizeMB=46,92`, `RELEASE_OK total=137,42s`. Opakovaná nezávažná `MSB3030` na
  `SpankyhoOptimizer.Core.dll` v `runtime-host-publish` (`selfContainedBuilt=false`).
- Instalátor ověřen před spuštěním i po něm:
  `ED9E269BEA5C5A1EE524462B55F20C6FE4DE56A74FD18CFA1375D196EAFB8806`, na ploše 1 soubor.
- Živý stav po `--silent-install`: `InstalledVersion 17.61.0.0`, `HKLM 17.61.0`,
  nainstalovaná `Spanky.NativeCore.dll` se hash rovná zdrojové (`12683fa6f335aeb3…`).
- Další kroky: čisté read-only kandidáty pro bodové čtení vyčerpány; zbývá jen GTweak
  `GTweakPortCatalog.StoreUpdatesTransaction.cs:120/122,199/201` – ten má uživatel
  prioritou až úplně nakonec.


## 17.61.0 - 22. 11. 2026, Dávka 46: audio z kořene, jednou enumerace při obnově
- `AudioEnhancementsTweakService.EnumerateEndpoints` otevíral `…\<id>\FxProperties` plnou
  cestou od `HKLM` a `RegistryBackupStore.RestoreOriginalKey` volal `GetValueNames()`
  dvakrát za sebou. Nyní relativní otevření z drženého audio kořene a jedny pole jmen.
  Měřeno bez zápisu: 14 endpointů, 0,56 / 1,14 ms proti 0,39 / 0,43 ms – méně volání,
  ne měřitelné zrychlení aplikace. Core i app build bez chyb, `116/116`, `43/43`,
  commit `d794cc9`.

- **Dávka 45:** inventura i mutace USB otevírají `Device Parameters` z již drženého
  rodičovského handle místo plné cesty od `HKLM` (jeden segment místo čtyř).
  Měřeno bez zápisu: 103 listů, plná cesta 3,8 / 5,9 ms proti 2,9 / 3,8 ms =
  **1,35x až 1,55x** na průchod. Sémantika ověřena zvlášť: writable otevření z read-only
  parent handle se chová stejně jako plná cesta (HKCU `Explorer\Advanced` obě platné,
  HKLM `Class\{4d36e968-…}\0001` bez elevace obě selžou), chybějící cesta vrací `null`.
- **Žádné nové ABI** (crate 13.8.0, `spanky_native_version()=0x000D2D00`). Nativní bodové
  čtení se do tohoto tvaru nedává: „otevřít a přečíst tři hodnoty“ je změřeno na 0,4x.
- Commity `8713b81` + `54bc710`: první obsahoval duplicitní závorku na konci
  `UsbPowerMutationService.cs` – při zachování CRLF konce řádku jsem špatně spočítal
  bajty. Odhalila to až striktní brána (CS1022 přes `SpankyhoOptimizer.Core`), vlastní
  build před tím běžel po starém. Druhý commit závorku odstraňuje a brána prošla.
  Lekce: po jakékoli úpravě EOL ověřit `git diff --numstat` a kompilaci před commitem.
- Cizí práce zůstala venku: `UsbHidInventoryService.cs` má v pracovním stromě konverzi
  WMI -> NativeCore, do indexu se dostal jen můj hunk (blob z HEAD + substituce,
  `git hash-object -w` + `git update-index --cacheinfo`).
- **Release 17.60.0:** brána `RELEASE_OK total=132,47s`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`, `RELEASE_READONLY_CORE_GATE verified=24/24`;
  kompakt 46,91 MB SHA `AD8919BE5F6B6CDB050CEBDB1CCE68A21080382F4FF2D717D1E80FE41A06650B`
  (přepočteno `hashlib`, shoda). Instalováno tichým režimem: `EXE_FILE=17.60.0.0`,
  `HKLM=17.60.0`, `Spanky.NativeCore.dll` v Program Files má tatéž hash jako
  `src/…/Native/` (`12683FA6…`), na ploše zůstal jeden installer.
  V bráně potřetí ne-fatální `MSB3030` (`runtime-host-publish`, `selfContainedBuilt=false`).
- Ověřeno: CoreTests `116/116`, QualityTests `43/43`. Žádný nový test, žádné diagnostické UI,
  žádná živá změna nastavení Windows, čtyři `Never` v power plánu nedotčeny.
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
