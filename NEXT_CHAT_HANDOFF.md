# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 (Spankyvole), živý gate `get-live-project-state.ps1 -AsJson`:
`SourceVersion 17.68.0`, `VerifiedReleaseVersion 17.67.0`, `InstalledVersion 17.67.0.0`,
`SourceHasUnreleasedChanges=true` (nerozepsaný zdroj je jen bump po bráně).

**Nesouměřitelné skutečnosti:** zdroj 17.68.0, ověřené vydání 17.67.0, instalované
17.67.0.0. Instalovanou verzi určuje výhradně live gate, ne název instalátoru.

**Dávka 60-61 (Debloater, vydáno jako 17.67.0).** `InstalledAppService.Scan`
četl `DisplayName` a `PublisherDisplayName` balíček po balíčku; obě hodnoty
přicházejí z resource mapy každého balíčku (~2,3 ms) a jsou nezávislé, takže je
fáze `ReadMetadata` čte šesti čtečkami do indexovaného pole. `PlanLogos` navíc
řeší log paralelně jen pro balíčky bez platné cache a výsledky vrací do map
počítadel sériově. Sdílené mapy a deduplikace `GroupBy(...).First()` zůstávají
sériové a v pořadí enumerace. A/B ve stejném buildu (`MetadataReaders` 6 proti
1): shrnutí 165–173 na 41–46 ms, teplý detail 268 na 145 ms, studený detail 840
na 293 ms (2,87x); počítadla i výstup shodné (`count=81 logoCache=81`, 81 missů
pak 81 zásahů, `logos=73`). RCW `Package` je agile (113 čtení z poolových vláken,
0 selhání). Zamítnuto: `FindPackage()` ve zpětné kontrole odebrání, protože se
tam čte jen `Id.FullName` (3,1 ms), a plán dvojitého čtení zásady Obchodu, který
je native už od dávky 47.

**Vydáno a nasazeno (17.67.0).** Brána RELEASE_OK 127,17 s, kompakt 46,93 MB SHA
`999F298F7F861A7FB088D2AB14E5CDF7508AD78C68F69ED3D720C34E7796CAB6` ověřený u
artifactu i desktop kopie, instalace `--silent-install` přes UAC. Po instalaci EXE
17.67.0.0, HKLM DisplayVersion 17.67.0, nativní DLL shodná s branou
(`01CB60C5...0126`). Předešlé 17.66.0 šlo branou 132,50 s s SHA
`08FDBC2E...6B18`.

**Proč registry a spawny dál nedávají smysl (dávka 56-59, čísla):** bodové
nativní čtení v inspektorech GTweak 0,90x; registrační zápis idempotentně
6,7 mikrosekundy proti 1 550 mikrosekundám za jediné durabilní psaní souboru;
190 ms sidebaru tvoří samotné ovládací prvky WinUI. Zbývající spawny (4krat
powercfg jako text guardu, po jednom pnputil, netsh, bcdedit) jsou skriptové
nebo zakázané polohy.

**Další krok:** největší zbývající číslo je workera: `Installed-app worker
inventory` 474–639 ms, přičemž sken je teď paralelní v obou procesech. Změřit
rozpad na start procesu, vlastní sken a přenos payloadu, a zmenšit jen to, co
prokáže rozdíl. Měnit pouze bezpečné vratné body, bez živých zásahů do systému
a bez nové diagnostiky v UI.

- **Konvence souborů:** kontrola `crlf == newline` nepostihne dvojité CR, je
  třeba ověřit i to; dva voiced vozy za sebou v textu dokumentu kontrolu
  spustí samy o sobě. Po úpravě EOL vždy `git diff --numstat` a kompilace.
  Python `replace`/indexing umí zkrátit dokument na hlavičku - po zápisu
  ověřit velikost a počet sekcí, ne jen řádek 1.
- **`GetValueKind` padá na chybějící hodnotu**, `GetValue` vrací null; parita
  se počítá z otevření klíče a přítomnosti hodnoty, ne z typu. Harness pouštěj
  pod `pwsh`, ne pod `powershell.exe` 5.1, a `File.Replace` tam chce
  tříargumentovou variantu nebo `File.Move` s přepisem.
- **Režim 6 má jen cizí volací místa.** `AiSystemPerformancePolicy.cs` i
  `AdaptivePowerRuntimeService.Tick.cs` jsou cizí nerozepsaná práce, takže se
  do commitu nedostanou; wrapper zůstává s výchozím `includeThreadCounts: true`
  a 3,72x platí pro instalovaný build, ne pro commitnutý strom.
- Cizí dirty soubor: filtrovat celé hunky, ne `-U3`; blob skládat substitucí
  nad `git cat-file blob HEAD:<path>`. `git status --porcelain` zde lže
  (content filters), používá se `git diff --numstat`; cizí práce přibývá
  během relace, dirty sadu kontrolovat těsně před stage.
- Výpis `dotnet test` je česky (`Úspěšné!`), grep `Passed!` vrací prázdné.
  Prázdný výstup nástroje není selhání; seznam cílů je vždy výstup příkazu.
- Instalace: `C:\Program Files\Spankyho Optimizer` (s mezerou), hlavní exe
  `SpankyhoOptimizer.exe`, `$LASTEXITCODE` po RunAs může zůstat prázdný.

**Neměnit:** čtyři `Never` v power plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO
VIDEOIDLE`, `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE` na AC) v
`PerformanceProfilesService` i v `PowerPlanGuardService.BuildGuardScript`;
žádná diagnostická UI; CoreTests allowlist 9 souborů / 116 testů a
QualityTests 43; `Contracts.cs`, `MainWindow.Workloads.cs`,
`HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`,
`WindowsModernizerService.Part03.cs`. Cizí rozpracovaná práce (nestagetovat):
`SystemRepairDiagnosticsService.cs`, `WindowsModernizerService.cs`,
`WindowsModernizerService.Part03.cs`, `MainWindow.Startup.cs`,
`UsbHidInventoryService.cs`, `AiSystemPerformancePolicy.cs`,
`AdaptivePowerRuntimeService.Tick.cs`, `FanProfileService.cs`,
`PowerPlanGuardService.cs`, `ServiceCatalogService.cs`,
`GTweakMaintenanceService.cs`, `SpankyhoOptimizer.Core.csproj`.
