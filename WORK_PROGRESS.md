## 17.110.0 - 24. 11. 2026, Dávka 107 (vydáno 17.109.0): BCD read nativně, proces pryč

- `bcdedit /enum {current}` bylo poslední primární čtení přes proces. Nový
  export `spanky_get_bcd_current_rows_utf8` (`bcd_store.rs`, crate `13.27.0`,
  ABI `0x000D4300`) čte hive `HKLM\BCD00000000` přímo z elevovaného procesu:
  `{current}` = hodnota `Element` pod `Objects\{bootmanager-guid}\Elements\
  24000001`, cílová `{guid}` se jím resolved; `Objects` se třídí podle
  `Description\Type` (`0x10100002` boot manager, `0x10200003` boot application).
- Důvod proč tabulka, ne plný text: `device`/`osdevice` jsou binární bloby,
  jejichž spelled podobu (`partition=C:`) nástroj dovodí až zástupci svazků a
  `IOCTL_STORAGE_GET_DEVICE_NUMBER`, a stejné id nese jiné jméno podle typu
  objektu (`21000001` = `osdevice` proti `filedevice`, `22000002` = `systemroot`
  proti `filepath`). Jména proto musí zůstat tabulkou nad 11 id, o která
  aplikace žádá; cokoli mimo ni je `-1` = žádný verdikt ⇒ nástrojová cesta.
- Parita `devtools/probe-bcd-store-native.ps1` (elevovaně, 10 zahřátých kol):
  `Native code=205 rows=9 ms=1.223`, `RESULT pairs=9 diffs=0 onlyNative=0`,
  `RATIO = 41.4x` (nástroj 50,6 ms). Devět párů je devět jmen, která na tomto
  store skutečně jsou; `disabledynamictick` a `useplatformclock` v `{current}`
  chybí, takže jejich present-větev stojí jen na tabulce a unit testech.
- 6 unit testů (`cargo test bcd_store`): unique names, `třída = (id >> 24) &
  0x0F` proti deklarovanému formátu, pokrytí dotazovaných jmen, výslovný seznam
  vyloučených id, formátování payloadů (`cs-CZ` bez koncové NUL, 1b boolean,
  8b LE token) a „vícehodnotový prvek nemá jedinou spelled podobu".
- Zapojeno na jednom místě: `BcdEditStateService.LoadAsync` native-first
  (cache, TTL, single-flight, `WriteMachineStable`, `Invalidate()`, `loadCount`
  i obě BCD smoky beze změny); read-back po `/deletevalue` už nespustí druhý
  proces a selže-li obojí, stále hází. `CatalogService` se nedotýká.
- Tvrzení z předchozí verze tohoto bloku, že port nemá dokázaný přístup k
  hodnotám, je vyvráceno: syrový `RegOpenKeyExW(KEY_READ)` + `RegEnumKeyExW`
  z Rustu `Elements` vyjmenoval, kde managed `OpenSubKey` selhal. Funkční chybu
  (čtení id prvku jako *názvu hodnoty* místo podklíče, návrat `-1` pro
  všechno) našla sonda, ne úvaha.
- Nástrahy: `RegEnumKeyExW` chce `Option<PWSTR>` a `RegQueryValueExW`
  `*mut REG_VALUE_TYPE` (ne `*mut u32`); relativní `open_below` bere `HKEY`
  hodnotou; sonda musí mířit na `src/.../Native/Spanky.NativeCore.dll` a běžet
  pod `pwsh` 7; `probe-power-guard-native.ps1` měl ABI jako přesnou shodu
  (`!= 0x000D4200`), což by vypršelo při každém dalším exportu – nyní je to
  spodní mez (`<`) a po bumpu zůstává `PROBE_POWER_GUARD_OK`, `TOTAL_DIFFERENCES 0`.
- Revize před instalací: nečitelný `Description\Type` žádného objektu se už
  nepřeskakuje (mohl by být druhým boot managerem), nýbrž znamená `-1`; řádky
  jsou opravdu seřazené podle jména (`allowedinmemorysettings` první).
- Vydáno: obsahové commity `824ff45` + `0f50156`, brána
  `RELEASE_OK total=127,78s` (`17.109.0 -> 17.110.0`), instalátor SHA
  `9653F882138C148DEF4AEEC707D5E1D465A5D0CEA5FE8B6D3603A6C2BCAAE3A2` (47,00 MB).
  Instalace `--silent-install` přes UAC doběhla bez chyby; EXE i RuntimeHost
  `17.109.0.0`, HKLM `17.109.0`, DLL `29017952…20E6A0A` / 812 032 B.
  CoreTests 116/116, QualityTests 43/43; vzhled ani UI se nezměnily.

## 17.108.0 (vydáno, 24. 11. 2026): Read gate registrace mostu odpovídá jádro

- `HardwareTelemetryBridgeService.Snapshot.cs` přešel ze `schtasks /Query` na
  `spanky_get_task_state` (24,75 → 0,50 ms). Opraven verdikt absence: scheduler
  vrací `0x80070002`, ne `0x80070490`; `tasks::is_absence` pokrývá oba i
  `0x80041325`, přístupové odmítnutí zůstává `-1`. Parita 37 jmen, 0 rozdílů.
- `/Create` (`0x80041318`), `/End` a `/Run` zůstávají nástrojové. Vydáno jako
  `f19ac69`, brána 135,94 s, SHA `8860C1D0…71F65`, EXE/HKLM `17.108.0`,
  DLL `7A3BEDE4…042E` / 802 816 B, 116/116 + 43/43.

## Dávky 72-105 (17.76.0-17.107.0) – zkráceně

Detaily, čítače a nástrahy jsou v CHANGELOGu; trvalá poučení v project
auto-memory.

- 105 / 17.107.0 (`f26cc6c`): tři brány stráže power plánu (`power_guard.rs`),
  parita 327 838 verdiktů, 0 rozdílů. Nález: `\s` ≡ `char.IsWhiteSpace`.
- 101-104 / 17.103.0-17.106.0: strážná pravidla a tabulky jmen
  (`entry_guard.rs`, `name_rules.rs`, `release_guard.rs`, `protected_names.rs`,
  `safety_tiers.rs`) – 1 064 371 verdiktů bez rozdílu. Principy: prázdná jehla
  nic neodpovídá; nad U+007F jádro od 103 odpovídá místo odmítnutí
  (`017F->S`); `IsNullOrWhiteSpace`/`IsPathRooted` zůstávají gramatika .NET.
- 97-100 / 17.99.0-17.102.0: brána privileged spouštění a katalog resolverů
  (`privileged_gate.rs`, `dns_upstream.rs`), klasifikační seznamy
  (`worker_actions.rs`, `critical_service.rs`), Default Guard matice.
  Nástraha: `IsCriticalService` volí `ToLowerInvariant`, která rozloží U+212A
  jinak než ignore-case. Nález mimo port: reset na DHCP zamítnut smlouvou –
  čeká na rozhodnutí zadavatele.
- 91-96 / 17.93.0-17.98.0: 13 otázek nad textem nástroje, kodeky `clixml.rs`,
  hranice slova, rádek `NTFS 8.3 names`, inventura ovladačů v procesu,
  revalidace schématu přes `PowerGetActiveScheme`; `defrag /A` zamítnuto.
- 72-90 / 17.76.0-17.92.0: rozbalení `DisplayName`, cílový dotaz na identitu
  balíčku, `powercfg /aliases`, `compact`, `wevtutil cl`, úklid diagnostiky
  (147,4 MB), bílé bliknutí (`hbrBackground`), memoizace `DebloatSearch`,
  IPv4 zápis MTU, seed Core v bráně, `PlanLogos` bez dvojího WinRT čtení.

## Still open

- Read strana uzavřena měřením na 143 místech `ProcessRunner.Run*` a posledním
  readem (`bcdedit /enum {current}`, dávka 107); `defrag /A` zamítnuto dříve.
  Fallbacky a mutace zůstávají.
- Zbylé nástroje jsou produkt nebo brána: `winget` (struktura jen v COM API),
  `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil` a `bcdedit /set` privilegovaný zásah, `tar -tf` samo,
  `whoami /groups` ověření tokenu, `GTweakLocalScriptService` skripty uživatele.
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  spuštěná nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API a je poslední; reálný čas otevření
  a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Pokrytí (ne rychlost), přeříkáno po davce 107: C# 163 544 ř. (`src/**/*.cs`
  bez `obj`/`bin`, 717 souborů), z toho `MainWindow*.cs` 46 969 = vzhled a
  `Services/` 108 809; Rust 33 040 ř. v 53 souborech a 383 `#[no_mangle]`
  exportů (382 z davky 106 + 1 nový, všech 383 jmen jedinečných, 0 mrtvých
  při skenu přes `src/**/*.cs` včetně `NativeLibrary.TryGetExport` řetězců).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91x,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
