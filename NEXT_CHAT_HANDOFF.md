# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 (Spankyvole), živý gate `get-live-project-state.ps1 -AsJson`:
`SourceVersion 17.65.0`, `VerifiedReleaseVersion 17.64.0`, `InstalledVersion 17.64.0.0`,
`SourceHasUnreleasedChanges=true` (Rust, wiring, CHANGELOG a tyto dva dokumenty před
commitem).

**Dávka 49-54 = 17.64.0.** `spanky_get_named_process_aggregate_utf8` zjišťoval velikost
tak, že volal sám sebe s nulovým bufferem - s counters tedy druhou plnou enumeraci
procesů, vláken a working setů, která se hned zahodí. Teď kreslí rovnou do bufferu a
naposledy odsouhlasenou délku drží v grow-only `AtomicUsize` hintu: 72,69 -> 37,62 ms
(1,93x) při byte-identických verdiktech (otisk `208698F5CA29`). Snapshot má nový režim 6:
stejnou podobu záznamu jako režim 3, ale bez system-wide projití vláken, které stojí
~26,7 ms. `TryGetProcessCpuSnapshot(includeThreadCounts: false)` ho bere jen v
`AiSystemPerformancePolicy`, jež vlákna nikdy nečte: 44,14 -> 11,88 ms (3,72x), 264/264
řádků, `nameDiff=0 statusDiff=0`, jen se mezi čteními pohnul working set.
`AdaptivePowerRuntimeService.Tick` zůstává na režimu 3, součty vláken spotřebovává. Crate
13.8.0, ABI `0x000D2D00` beze změny. Dávka 50-52 jsou alokační úspory v `dir_walk` a PDH
(1,04x = pod prahem, tvrdíme jen alokace); dávka 53 je oprava dvojmo zakódované češtiny v
uživatelské hlášce `WriteServiceStartType`.

**Změřeno a zamítnuto:** držení rodiče v `InterruptLatencyService` dalo 1,04x při paritě
13/21/13/5 - dva listy nad jedním rodičem se nevyplatí. **Pravidlo:** held-parent se měří
proti stejné hloubce volání a vyžaduje dost dětí nad týmž handle.

Brána 17.64.0: CoreTests 116/116 (z toho 24/24 read-only politika), QualityTests 43/43,
`RELEASE_OK total=133,05s`, tamper/pinned-hash/scoped-rollback OK. Kompakt 46,92 MB SHA
`2EB23C97F92092D55742D043D85123D4BCAB2854D54DE2DE84DE46217B86904B` (potvrzeno
`Get-FileHash`), `--silent-install` přes UAC s `EXIT=0`: `EXE_FILE=17.64.0.0`,
`HKLM SpankyhoOptimizer = 17.64.0`, `Spanky.NativeCore.dll`
`01CB60C5DEC703068FF11EA57DC1ABDB8EC67C576E46479234C9810CA7860126` (proti `12683FA6…`,
jádro se měnilo). Nezávažná `MSB3030` (`runtime-host-publish`, `selfContainedBuilt=false`)
- hlásit.

- **Past s konci řádků (opakuje se):** kontrola `crlf == newline` nepomůže proti dvojitému
  CR, je třeba navíc ověřit, že se žádné dva vozíky za sebou nevyskytují. Textový literal dvojitého
  CR v dokumentu kontrolu tripne sám o sobě, proto ho v dokumentech popisovat slovy. Po
  úpravě EOL vždy `git diff --numstat` + kompilace, pak commit.
- **`GetValueKind` padá na chybějící hodnotu**, `GetValue` vrací null - parita se počítá
  z otevření klíče a přítomnosti hodnoty, ne z typu. Cesta ke klíči `Enum` má tři hladiny; dvě
  stačí k falešně prázdné paritě.
- Harness pouštěj pod `pwsh`, ne pod `powershell.exe` 5.1 - tam chybí `[NativeLibrary]` a
  skript skončí na `DIR_ABORT`. `$pid` je automatická proměnná; v Bash dvojitých
  uvozovkách se `\$var` expanduje špatně, použij lomítka.
- Cizí dirty soubor: filtrovat celé hunky, ne `-U3`; blob skládat substitucí nad
  `git cat-file blob HEAD:<path>`. `git status --porcelain` zde lže (content filters) ->
  `git diff --numstat`; cizí práce přibývá během relace, dirty sadu kontrolovat těsně
  před stage. Přibyly `FanProfileService.cs`, `PowerPlanGuardService.cs`, `ServiceCatalogService.cs`.
  Výpis `dotnet test` je česky (`Úspěšné!`), grep `Passed!` vrací prázdné.
- **Režim 6 má jen cizí volací místa.** `git grep TryGetProcessCpuSnapshot HEAD -- src`
  najde pouze definici v `RustNativeCore.cs` - oba volající (`AiSystemPerformancePolicy.cs`,
  `AdaptivePowerRuntimeService.Tick.cs`) jsou cizí nerozepsaná práce, takže do commitu
  nechodí. Wrapper zůstává s výchozím `includeThreadCounts: true` = režim 3, chování
  commitnutého stromu se nemění; 3,72x platí pro instalovaný build.
- Prázdný výstup nástroje není selhání; seznam cílů je vždy výstup příkazu, ne paměť.
  Instalace: `C:\Program Files\Spankyho Optimizer` (s mezerou), hlavní exe
  `SpankyhoOptimizer.exe`, `$LASTEXITCODE` po RunAs může zůstat prázdný.

**Neměnit:** čtyři `Never` v power plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
`SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE` na AC) v `PerformanceProfilesService` i
v `PowerPlanGuardService.BuildGuardScript`; žádná diagnostická UI ani nová metadata do UI;
CoreTests allowlist 9 souborů / 116 testů a QualityTests 43; `Contracts.cs`,
`MainWindow.Workloads.cs`, `HardwareTelemetryBridgeService.Snapshot.cs`,
`MainWindow.Regression.cs`, `WindowsModernizerService.Part03.cs`. Cizí rozpracovaná práce
(nestagetovat): `SystemRepairDiagnosticsService.cs`, `WindowsModernizerService.cs`,
`WindowsModernizerService.Part03.cs`, `MainWindow.Startup.cs`, `UsbHidInventoryService.cs`.

**Další krok:** odevzdat commit této skupiny jen v mých souborech (cizí work zůstává v
worktree) a přejít na dávku 61-63 nad `GTweakPortCatalog` - SettingSync 18 otevření,
ExplorerHome/OneDriveNav/Gallery CLSID skupiny, Store/Uar/Speech/PcHealth/Ceip/
LockScreenTimeout dvojí otevření. Debloater/GTweak má uživatel prioritou až úplně
nakonec; další release bude 17.65.0.
