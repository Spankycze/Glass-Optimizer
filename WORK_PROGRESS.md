## 17.77.0 - 22. 11. 2026, Dávka 72: zbytečná diagnostika odstraněna (vydáno jako 17.76.0)

- Uživatel zvolil všechny čtyři rozsahy. Mrtvé self-check kódy: rekord
  `CursorDiagnostics` (41 API členů) + `CursorThemeService.GetDiagnostics` +
  `HotspotValid`, `ShowSelfDiagnosticsAsync`, `ExportManualCrashReportAsync`,
  `SelfDiagnosticsService.RunAsync` + `LastReport`, celý `CrashReportService`
  (80 řádků) a soubor `MainWindow.OverviewHudTelemetry.cs` (mrtvý wrapper).
  Cesta `"selfdiag" => RunLocalAsync` ve `WorkerHostService.cs:108` zůstává.
- Šum v logu: 45 markerů `_PHASE/_STAGE/_BATCH` se v `src/` už nevyskytuje,
  `LogService.BeginScope` netiskne `START` a `END` jen nad 200 ms. Na starším
  kompletním session logu (4 216 řádků / 459 566 B) šlo o **1 124 řádků
  (26,7 %)** a **130 889 B (28,5 %)**; relace 22:37 po instalaci má těchto
  markerů 0 a `SCOPE START` 0 (22 END zůstalo, všechny nad 200 ms).
- Metriky v UI: kromě mrtvého HUD wrapperu nic dalšího není – zbývající
  `BuildDashboardMetric` dlaždice jsou produktové shrady sekcí, `LiveMetrics`
  je dashboard (sourovně vstup `visual-regression.ps1` a
  `LiveMetricsRegression.cs`), tedy záměrně zachováno.
- Disk 147,4 MB: `etwprof-target` 146,64 MB / 356 souborů,
  `ai-action-journal.bin` + `.bin.tmp` 28 431 B (název se v `src/` nevyskytuje
  ani jednou a po smazání se neobnovil), 51 výpisů pádů starších 30 dní
  735,3 KB (zbývá 76 / 0,86 MB). Nesahali jsme na `.lock`/`.lease`,
  `DriverCache\*.partial`, `updates\` (retention 14 dní / 2 instalátory) ani
  `LOCALAPPDATA\Backups` (vratnost registrů).
- API: 46 stažených signatur připsáno do
  `quality-reviewed-api-retirements.txt`; `api-compat-gate.ps1` je vyhodnotí
  jako přezkoumané. Brána je volaná jen z `build-full-test.ps1:58`,
  `quality-audit.ps1:46` a `smart-quality.ps1:26`, ne ze `build-release.ps1`.
  V HEAD zůstává 5 cizích rozpadlých záznamů (`NativeDiskProbe|TrimEnabled`,
  `StorageDeviceInsight|TrimEnabled`, `WindowsModernizerSnapshot|BattleNetDelayed`,
  `NativeClipboardService`, `WindowsActions|GetActivePowerPlanAsync`) a 1
  přidaný (`AppUpdateService|CheckOfficialGithubAsync`) – nejsou moje,
  nezasahoval jsem.
- BRÁNA ZACHYTILA MOJI CHYBU: tři odmazané logy byly jediným těvem `if` bez
  závorek, takže hlavička spolkla další příkaz (`navigationCts.CancelAfter`,
  `QueueReferenceOverviewCardBatch`, navazující davka postranní lišty).
  `--full-smoke` padl s exit 51 na `overview: layout se ani po čekání
  nenačetl`. Oprava `88547ce` odstranila i hlavičky; mechanický sken commitu
  na vzor „odstraněný řádek = jediné tělo if“ už nic dalšího nenašel.
- Vydáno a nainstalováno jako **17.76.0**: brána 153,3 s, exit 0; instalátor
  SHA `B992AE218FDE579905BD30FA60D120B43C11B65D7CD1BE3E61EF13E85A01E170`,
  46,93 MB; install exit 0; EXE i DLL `17.76.0.0`, HKLM `17.76.0`,
  live `VerifiedReleaseVersion=17.76.0`, `SourceVersion=17.77.0`. Nativní
  DLL beze změny: `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`,
  667 648 B, ABI `0x000D2F00`, crate `13.9.0`.

## Dávka 71 (17.75.0) – zkráceně

- Davkový snapshot jmen procesů se do `StopProcessesAsync` nevrátil: výrobní
  dvojice jmen dávají 0,80–0,86× (sonda se čtyřmi jmény tvrdila 2,15×),
  prázdný výsledek vrací `-1`, což je zároveň sentinel „žádný verdikt“.
  Návrat z blobu `8df1a5e~1`, 46,41 s build. Brána 143,84 s, SHA
  `9523D5298425E70F4BA3DC63323FE99EB8A614C3D355100D905DC81DF07936D9`.

## Still open

- Read strana portu je vyčerpaná (dávky 68, 69, 71); mimo GTweak/Debloater,
  který jde až úplně nakonec, nezůstává další wait na port.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal“
  91× v logu 21:11–22:42 (vlastní cesta `ai-third-party-idle-ownership.json`,
  začalo před úklidem disku) a dříve měřených 65 selhání `Missing --worker-out`
  s `Environment.Exit(70)`; `CrashDumpService` nemá retenční okno.
- Odstraněné diagnostické panely už v UI nejsou – uživatel zakázal jakékoli
  nové diagnostiky.
