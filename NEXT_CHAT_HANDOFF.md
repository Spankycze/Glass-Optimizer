# Next chat handoff

## Živý stav (22. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson`)

- Source `17.77.0`, VerifiedRelease `17.76.0`, Installed `17.76.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,93 MB, SHA256
  `B992AE218FDE579905BD30FA60D120B43C11B65D7CD1BE3E61EF13E85A01E170`,
  install exit 0, HKLM `DisplayVersion=17.76.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`,
  667 648 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer` (tato dávka do něj nesáhla).
  Runtime ABI `0x000D2F00`, `RuntimePolicyAbi` `0x000D1900`, crate 13.9.0.
- Commity: `b62562d` (dávka 72, odstranění diagnostiky),
  `88547ce` (náprava tří visících hlaviček `if`), záznam vydání je další.

## Dávka 72 – zbytečná diagnostika pryč (vydáno jako 17.76.0)

- Čtyři rozsahy najednou: mrtvé self-check kódy, šum z fází/časování,
  diskové nánosy, metriky v UI. Odstraněny `CursorDiagnostics` +
  `GetDiagnostics` + `HotspotValid`, `ShowSelfDiagnosticsAsync`,
  `ExportManualCrashReportAsync`, `SelfDiagnosticsService.RunAsync` +
  `LastReport`, celý `CrashReportService` a soubor
  `MainWindow.OverviewHudTelemetry.cs`. Worker `"selfdiag"` zůstává.
- 45 markerů `_PHASE/_STAGE/_BATCH` zmizelo z `src/` úplně, `BeginScope`
  netiskne `START` a `END` jen nad 200 ms. Na starším kompletním session
  logu to bylo **1 124 z 4 216 řádků (26,7 %)** a **130 889 z 459 566 B
  (28,5 %)**; relace po instalaci má těchto markerů 0.
- 147,4 MB uvolněno z disku, u všeho s dokladem, že je to nečtené nebo
  mimo retention. `LiveMetrics`, `VerifyPopupCzechLabelsAsync`,
  `.lock`/`.lease`, `DriverCache\*.partial` a `updates\` zůstaly.
- 46 přezkoumaných stažení API do
  `quality-reviewed-api-retirements.txt` (brána `api-compat-gate.ps1` není
  součástí `build-release.ps1`; pěti cizích rozpadlých záznamů jsem se
  nedotýkal).

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je
  vyčerpaná (dávky 68 zdroj, 69 produkční časy, 71 davkové procesy),
  mutace registrů mají spodní mez danou durabilním zápisem (6,7/6,8/10,8 µs
  proti 1 550 µs za zápis souboru). Smysl má jen další kandidát vybraný
  z produkčních časů, ne další měření stejné třídy; Debloater až úplně
  nakonec.

## poučení pro příště

- A/B sonda musí brát tvary vstupů z výrobní tabulky (počty jmen, počty
  řádků), ne z volitelné sondy; rozdíl N=2 proti N=4 zde otočil verdikt.
- `build-release.ps1` pouze přes `pwsh` 7. Pod `powershell.exe` 5.1 selže na
  `[Convert]::FromHexString` v `Verify-OptimizerReleaseArtifactManifest.ps1`
  a nevznikne žádný instalátor.
- Odstranění jedné logovací věty bez složených závorek pod `if` změní
  sémantiku – `if` si vezme následující příkaz. Vzor musí projít mechanicky
  celý diff, kompilátor na něj varování nemá.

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
vstupů z výrobních dat) → blok CHANGELOG **před** bránou → commit →
`build-release.ps1` pod `pwsh` 7, výstup do souboru → SHA instalátoru →
`--silent-install` přes UAC → EXE/DLL/HKLM kontrola →
`get-live-project-state.ps1 -AsJson` → commit record → 0 dirty.
