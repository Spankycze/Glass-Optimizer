# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` v 10:05)

- Source `17.86.0`, VerifiedRelease `17.85.0`, Installed `17.85.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,94 MB, SHA256
  `C72B193656331C94C1B08B7AFE87ED8C4AD133CBA26A27D7947EF11679B9680A`,
  HKLM `DisplayVersion=17.85.0`, EXE i RuntimeHost `17.85.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `ECC42C82EB9184FFEFDC862CCC1306AC4F2B72FFDD4A8E7D876801324F965BBB`,
  669 184 B, stejné v `src/SpankyhoOptimizer/Native` i v Program Files.
  Runtime ABI `0x000D3000`, `RuntimePolicyAbi` `0x000D1900`, crate 13.9.0.
- Commity: `af030b8` (dávka 82), `ea3aa72`+`fb0bab9` (81), `a2559f4` (80),
  `64e2116` (79), `642d200` (78).

## Dávka 82 (vydáno jako 17.85.0) – název balíčku rozbaluje shell

- `Package.DisplayName` se maršaluje znovu pro každý nový objekt projekce:
  36-40 ms teplý, 111-131 ms studený nad 81 pending balíčky.
- AppModel Repository (`…\AppModel\Repository\Packages\<PackageFullName>`)
  drží i `DisplayName`: obchody jako text, systémové balíčky v indirektní
  podobě `@{…?ms-resource://…}`. Nový export
  `spanky_resolve_indirect_string_utf8` váže `shlwapi!SHLoadIndirectString`
  dynamicky z `System32`; ABI `0x000D3000`, gate `ShellIndirectStringAbi`.
- Fail-closed: přijímá se jen neprázdná odpověď bez `ms-resource:` prefixu,
  jinak zůstává projekce. Sonda: 59/81 přijato, 0 přijatých rozdílů, 21
  fallback (resource identifikátor), 1 bez hodnoty; studený 131 → 45 ms,
  teplý 36-40 → 23-24 ms. `PublisherDisplayName` v registru není.
- `TryRepositoryValue` je teď společné čtení pro kořen i název balíčku.

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je měřeně
  uzavřená (68, 69, 71, 75, 76, 80, 81, 82), alokační dluh ve filtru
  Debloateru splacen (77), IPv4 zápis MTU zprovozněn (78). V miss pasáži zbylo
  ~209 ms: `PublisherDisplayName` mimo registr, 21 resource-map fallbacků
  (projekce je musí udělat), psaní na disk 1-5 ms. Z GTweaku/Debloateru
  nezbývá přenositelný povrch; `PackageManager` mutace zůstávají řízené.
- Dál má smysl jen dávka s řádovým efektem: produkční `debloat.log` má na
  inventurním pasu rozptyl 41-53 ms, takže ~10 ms v něm neověřím – důkaz musí
  zůstat v kompilované sondě.
- Debloater opatrně: strážné brány, čtecí cesty a ochranná omezení zůstanou,
  žádné živé odinstalace ani plošné vypínání služeb.
- Dluží uživatel: vizuální potvrzení bliknutí při otevírání/zavírání
  (17.77.0/17.78.0) – na dálko se změřit nedá.

## poučení pro příště

- `SHLoadIndirectString` rozbalí název obchodního balíčku, ale u systémových
  balíčků vrátí řetězec začínající `ms-resource:` – to není odpověď, musí se
  zamítnout a spadnout na projekci (21/81).
- Sonda nesmí míšet pořadí pasů: projekce maršalovaná v předchozím pasu zlevní
  ten následující. Každý pas potřebuje vlastní čerstvý `Fill()`; pro studený
  číslo spustit produkční cestu jako první (`d82probe 2 prod`).
- `GC.GetTotalAllocatedBytes` je per-thread metrika – v paralelním pasu změří
  jen vlákno volajícího, proto se z ní nedělá žádné tvrzení.
- Buněčný formát exportů je caret escapovaný (`^^ ^I ^J ^M ^Z`), ne backslash;
  sonda musí použít tutýž `DecodeCell` jako production, jinak vymyslí vlastní
  rozdíly.
- Mikrobenchmark v PowerShellu nadhadnotí smyčku o dva řády; rozhodovat musí
  zkompilovaná sonda. Agregátor markerů musí vyloučit `ageMs`.
- A/B sonda musí brát tvary vstupů z výrobní tabulky (počty jmen, počty řádků).
- `build-release.ps1` pouze přes `pwsh` 7; výstup mimo `artifacts/` (maže se),
  verdikt je v `.ai-state/LAST_RELEASE_CHECKPOINT.json`.
- `Start-Process -Verb RunAs -Wait -PassThru` nechává `ExitCode` prázdný –
  instalaci dokazují EXE FileVersion, hash DLL a HKLM `DisplayVersion`.
  `powershell.exe -Command "… $_ …"` z Bashu se rozepíše – data do jednoduchých
  uvozovek, složitější příkazy do `.ps1` s `-File`.
- `LoadLibraryExW` chce PCWSTR vlastního UTF-16 bufferu (`s!` je ANSI/counted);
  `GetProcAddress` naopak `PCSTR`. Navázaná funkce se cachuje jako `Option` –
  selhání se má cachovat, ne opakovat na každém volání.
- WinRT projekce `Package` necacheuje čtené vlastnosti; vyčíst jednou a předat
  řetězcem.

## Neměnit

- `PowerPlanGuardService.BuildGuardScript` — čtyři `call :ensure` na
  `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`, `SUB_SLEEP STANDBYIDLE 0`,
  `SUB_SLEEP HIBERNATEIDLE 0` a stejné čtyři v `PerformanceProfilesService`.
- `src/SpankyhoOptimizer.Core/Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`,
  `WindowsModernizerService.Part03.cs`.
- `tools/CoreTests/CoreTests.csproj`: 9 zdrojů, 116 testů (24 v bráně,
  92 cíleně), QualityTests 43 zvlášť. Přidávat testy ani starou 3 372-case
  sadu nespouštět.
- Žádná nová diagnostická UI, žádné živé změny NIC/DNS/registru/driverů,
  žádný restart Windows, Chrome, Firefox ani RuntimeHostů mimo instalátor.

## Postup cyklu

Změna → cílený důkaz (sonda na `src/.../Native/*.dll` pod `pwsh`, tvary
vstupů z výrobních dat, vlastní čerstvé objekty na pas) → blok CHANGELOG
**před** bránou → commit → `build-release.ps1` pod `pwsh` 7, výstup mimo
`artifacts` (tee do `%TEMP%`) → `--silent-install` přes UAC → EXE/HOST/DLL/HKLM
kontrola → `get-live-project-state.ps1 -AsJson` → produkční log → přepis
WORK_PROGRESS ř. 1 na nové Source číslo → record commit → 0 dirty.
