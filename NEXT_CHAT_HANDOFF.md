# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~11:27 (Spankyvole):
- **Zdroj 17.57.0** (cyklus otevřela brána), **ověřené vydání 17.56.0**, **instalováno
  17.56.0.0** (installer SHA
  `337153BC56C20752DD68696A8119F6AF28D25A669AD4BD4BD4CDCCA3B858D348`, 46,90 MB,
  `INSTALLER_EXIT=0`, `EXE_FILE=17.56.0.0`, `EXE_PRODUCT=17.56.0+8f93e28…`,
  `HKLM[SpankyhoOptimizer] Glass Optimizer=17.56.0`, instalovaná
  `Spanky.NativeCore.dll` `12683FA6F335AEB301DCEBEC…9F4A59B0` = táž DLL jako ve `src/…/Native/`
  i jako DLL, nad které běžel paritní harness; `RELEASE_OK total=136,78s`,
  CoreTests `116/116`, QualityTests `43/43`, `ARCHITECTURE_GATE` v bráně pass).
- **Dávka 41 = registry point-read nativně** (commit `8f93e28`, ABI `0x000D2D00`, crate
  13.8.0): `GetValueKindSafe` volal `GetValueNames()` - úplnou enumeraci jmen hodnot - jen kvůli
  existenci jedné hodnoty, na klíči se 77 hodnotami desítky `RegEnumValueW`.
  `spanky_read_registry_value_utf8` dělá `RegOpenKeyExW` + jeden `RegQueryValueExW`, tedy 2
  volání bez ohledu na velikost klíče, a vrací řádek v téže gramatice buněk jako celoklíčový
  snapshot, takže dekoduje týž `TryDecodeValue`. Zapojeno: `ReadRuleValue` nad
  `WindowsDefaultGuardService` (scan, machine stavy, pre-repair read),
  `AiTweakRuntimeService.CaptureAsync`, `AiSecurityHardeningService.Read` a dvě čtecí smyčky
  `AudioEnhancementsTweakService`. Měřeno elevovaně ve stejném procesu: `rules=11 present=6
  absent=5 no_verdict=0 mismatch=0`, `values=246 mismatch=0` (druhy 1/2/3/4/7 proti vydanému
  exportu), `MARSHALLED differs=0`, `median 0,646 ms -> 0,253 ms = 2,56x`,
  `alloc 21707 -> 1800` B na sken 11 pravidel.
- **Záměrně zůstává managed:** writable recheck a read-back kolem opravy (vázané na handle,
  nativní otevření podruhé by byl jiný pohled do klíče než pod tím, se kterým se zapisuje), a
  QWORD parita nemá důkaz, protože zápis do registry je ve vývoji zakázán a žádná
  naměřená hodnota QWORD nenosila. No-verdict vždy padá na managed čtení, takže nedostupný
  klíč zůstává `(nezjištěno)` a nezmění se v tvrzení o smazaném nastavení.
- **Okamžitý další krok (dávka 42):** `ServiceCatalogService.Scan` a
  `AppDetectionService.AddFromUninstall` potřebují stromový (ne point) registry export -
  inventorováno, nezahájeno; inventura zbývajících mrtvých exportů mostu přes
  `NativeLibrary.TryGetExport` (grep přes `DllImport` nestačí). **Debloater/GTweak funkce až
  úplně nakonec.** Před jakýmkoli tvrzením o verzi znovu `get-live-project-state.ps1 -AsJson`.
- **Recept, který drží commit čistý:** diff si projdi `git diff -U1 -- <soubory>` po hunku;
  `git status --porcelain` tady lže (content filters). Letošní dávka měla ve 13 souborech jen
  vlastní hunky, takže šly nacpat celé - u souboru s cizí prací (`NativeSystemProbeService.
  Part02.cs`, 163 cizích řádků WMI úklidu) stavět blob z `git cat-file blob HEAD:<path>` a
  `-U3` hunky nefiltrovat. `CHANGELOG.md`, `WORK_PROGRESS.md` i handoff jsou CRLF - Python zápis
  s `newline="\n"` z nich udělá LF a diff naskočí na tisíce řádků. Hlavička `WORK_PROGRESS.md`
  musí být `## <SpankyVersion> `, kontroluje ji QualityTests; brána sama bumpne zdroj na další
  cyklus, takže po `RELEASE_OK` už hlavička odpovídá vydané verzi, ne nové zdrojáku.
- Souběžná cizí práce v pracovním stromě (necommitnutá, zachovaná): TFM `net10.0` → `net11.0`
  ve `SpankyhoOptimizer.csproj`, WMI úklid v `NativeSystemProbeService.Part02.cs`,
  `GuardScriptLfBytes` cache ve `PowerPlanGuardService.cs`, MMAgent refactor v
  `WindowsActions.Part02.cs`, `ProfileCacheGate` ve `FanProfileService.cs`, `RustNativeCore.Power*`
  delegace v `AdaptivePowerRuntimeService.*`, ~330 dalších souborů a untracked testy.
- Neměnit: čtyři `Never` hodnoty time-off plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v `PerformanceProfilesService`
  i `PowerPlanGuardService.BuildGuardScript`, `Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`, allowlist 9/116
  a 43/43, striktní brány. Žádné nové diagnostické UI.
