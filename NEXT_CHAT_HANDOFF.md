# Next chat handoff

## Živý stav (22. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson`)

- Source `17.72.0`, VerifiedRelease `17.71.0`, Installed `17.71.0.0`.
- Instalátor: `artifacts\release\Glass_Optimizer_Setup_Compact.exe`, 46,94 MB,
  SHA256 `616BB39877B0C6207EF1EC474E29A79DAF79BBFFB32DA196E2559F4F62B7CE78`.
- Nativní jádro SE ZMĚNILO: `Spanky.NativeCore.dll`
  SHA256 `461371CCD93686865EABFCBE6FA2DE14C4FC78817F35025FE5DE8607E55C3CDA`,
  670 208 B, a to i v `C:\Program Files\Spankyho Optimizer`. Dosavadní
  `01CB60C5…0126` platilo od 17.69.0; ABI zůstává `0x000D2D00`, C# brána
  `>= 0x000D1900`.

## Dávka 65 (17.71.0, commit `62638ca` + record)

- Z crates pryč `spanky_try_read_process_cpu_time` — jediný export bez
  volajícího přes `[DllImport]` i `NativeLibrary.TryGetExport` napříč `src/`
  a `tools/`, bez voliče uvnitř crates. Zapojený dvojčec
  `spanky_try_read_current_process_cpu_ticks` zůstal.
- Dokončeny tři audity cizí práce uložené v `f4616af`: privilegia worker akcí,
  holé `catch` vypínající jádro, a třída „smazaný managed fallback“. Bez
  nálezu kromě evikcí, opravených už v dávce 64.
- Pozor na metodu: sken jen přes `[DllImport]` lže. Dynamicky se váže
  `spanky_runtime_host_should_run_in_session`
  (`RuntimeHostNativeSessionPolicy.cs:33`).

## Další krok

- Žádný povinný nedokončený úkol. Strom je 0 dirty. Pokud pokračuješ, měř
  přínos, ne pohyb kódu: `disconnected-usb-hid-remove` má plné pokrytí
  včetně privilegií, ale žádného volajícího — nevtlačuj do něj UI bez zadání.
- Read strana portu je vyčerpaná (GTweak point-read 0,90x, sidebar 190 ms
  tvoří WinUI prvky, registrační zápis 6,7 µs proti 1 550 µs za durabilní
  zápis souboru). Mutace vyžadují živý zásah, který je zakázán.

## Neměnit

- `PowerPlanGuardService.BuildGuardScript` — čtyři `call :ensure` na
  `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`, `SUB_SLEEP STANDBYIDLE 0`,
  `SUB_SLEEP HIBERNATEIDLE 0` a stejné čtyři v `PerformanceProfilesService`
  (ověřeno po bráně). `schtasks /TR` tamtéž a v
  `WindowsModernizerService.Part03.cs:209` se nedotýkat bez živého důkazu.
- `src/SpankyhoOptimizer.Core/Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`,
  `WindowsModernizerService.Part03.cs`.
- `tools/CoreTests/CoreTests.csproj`: 9 zdrojů, 116 testů (24 v bráně,
  92 cíleně), QualityTests 43 zvlášť. Přidávat testy ani starou 3 372-case
  sadu nespouštět.
- Žádná nová diagnostická UI, žádné živé změny NIC/DNS/registru/driverů,
  žádný restart Windows, Chrome, Firefox ani RuntimeHostů mimo instalátor.

## Postup cyklu

Změna → cílený důkaz → blok CHANGELOG **před** bránou → commit →
`build-release.ps1` (výstup do souboru, ne do roury) → SHA instalátoru →
`--silent-install` přes UAC → EXE/DLL/HKLM kontrola → commit record →
0 dirty. První `git grep` pro mrtvé exporty kombinuj s řetězci `TryGetExport`.
