# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~12:45 (Spankyvole), živý gate `get-live-project-state.ps1 -AsJson`:
`SourceVersion 17.60.0`, `VerifiedReleaseVersion 17.59.0`, `InstalledVersion 17.59.0.0`,
`SourceHasUnreleasedChanges=true` (jen tento handoff a `.ai-state`).

**Dávka 44 = korekce dávky 43**, commit `b2f7298`, vydáno jako 17.59.0 a nainstalováno.
Dávka 43 zrychlila 11 souborů přes `spanky_read_registry_value_utf8`, ale A/B harness
pořád enumeroval `GetValueNames()` i tam, kde produkce ne. Přeměřeno produkčními tvary:
`SHAPE_NAMES 9,0x` (managed enumeruje jména), `SHAPE_DEEP 1,1x`, `SHAPE_CHILD 0,3-0,7x`,
`SHAPE_MULTI 0,4x` (snapshot na 2-4 hodnoty). Vráceno 9 souborů a helper
`RustNativeCore.ValueOf`; nativní zůstává pouze
`WriteAheadTransactionService.HasExactAppliedDword` (9,0x, 125,6 ms proti 13,9 ms).

**Pravidlo měření:** A/B proti kódu, který aplikace reálně volá. Bodové čtení jen tam, kde
managed enumeruje jména; snapshot jen tam, kde volající spotřebuje většinu klíče; read na
již otevřeném handle transakce a existence-only sondy zůstávají managed (0,3-0,8x).

Brána 17.59.0: `RELEASE_OK total=134,45s`, `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
`RELEASE_READONLY_CORE_GATE verified=24/24`; CoreTests `116/116`, QualityTests `43/43`.
Kompakt 46,92 MB, SHA `4C34DCD4BB4D442D023042354D51AE2863DF524517743603FDD1A8EE58295483`
(přepočteno `hashlib`), instalace `--silent-install` přes UAC: `EXE_FILE=17.59.0.0`,
`HKLM SpankyhoOptimizer = 17.59.0`,
`C:\Program Files\Spankyho Optimizer\Spanky.NativeCore.dll` má shodný hash jako
`src/SpankyhoOptimizer/Native/Spanky.NativeCore.dll` (`12683fa6f335aeb3…`).
Žádné nové ABI: crate 13.8.0, `spanky_native_version()=0x000D2D00`.
V bráně ne-fatální `MSB3030` (`runtime-host-publish`, `selfContainedBuilt=false`) - hlásit, ne mlčet.

- Cizí dirty soubor: filtrovat celé hunky, ne `-U3`; blob skládat substitucí nad
  `git cat-file blob HEAD:<path>`. `git status --porcelain` zde lže (content filters) -> `git diff --numstat`.
- Python zápis musí joinovat explicitně `\r\n`; Windows cesty v řetězci jen jako raw string (`\U`, `\P`).
- Prázdný výstup nástroje není selhání - ověřit `git diff --numstat` / `grep`, ne opakovat edit.
- Seznam cílů k úpravě je vždy výstup příkazu (`grep -rl`), nikdy paměti; po resume i po kompakti inventuru opakovat.
- `$LASTEXITCODE` po `Start-Process -Verb RunAs` může zůstat prázdný; hlavní exe je `SpankyhoOptimizer.exe`.
- Instalační adresář je `C:\Program Files\Spankyho Optimizer` S MEZEROU.

**Neměnit:** čtyři `Never` v power plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
`SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE` na AC) v `PerformanceProfilesService` i
v `PowerPlanGuardService.BuildGuardScript`; žádná diagnostická UI; CoreTests allowlist
9 souborů / 116 testů a QualityTests 43; `Contracts.cs`, `MainWindow.Workloads.cs`,
`HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`.
Cizí rozpracovaná práce (nestagetovat): `SystemRepairDiagnosticsService.cs`,
`WindowsModernizerService.cs`, `WindowsModernizerService.Part03.cs`, `MainWindow.Startup.cs`.

**Další krok:** čistí read-only kandidáti dosud bez nativní cesty nezbývají. `GetValueNames()`
je ještě v katalogech GTweak/Debloateru (až úplně nakonec), na handlech transakce
(`RegistryAtomicSnapshot:81/106`, `StartupManagerService.Part02:159`,
`CursorCommunityPackService:290`, `WallpaperThemeService:107`) a v již zapojených souborech.
Bez živých změn registry, driverů, služeb ani power plánu; mutace jen s read-back a důkazem.
