# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 (Spankyvole), živý gate `get-live-project-state.ps1 -AsJson`:
`SourceVersion 17.66.0`, `VerifiedReleaseVersion 17.65.0`, `InstalledVersion 17.65.0.0`,
`SourceHasUnreleasedChanges=true` (nerozepsaný zdroj je jen bump po bráně).

**Nesouměřitelné skutečnosti:** zdroj 17.66.0, ověřené vydání 17.65.0, instalované
17.65.0.0. Instalovanou verzi určuje výhradně live gate, ne název instalátoru.

**Co je rozepsané a hotové (dávka 60, Debloater).** `InstalledAppService.Scan`
četl `DisplayName` a `PublisherDisplayName` balíček po balíčku; obě hodnoty
přicházejí z resource mapy každého balíčku (~2,3 ms) a jsou nezávislé, takže je
nová fáze `ReadMetadata` čte šesti čtečkami do indexovaného pole. Sdílené mapy
log a deduplikace `GroupBy(...).First()` zůstávají sériové a v pořadí enumerace.
A/B ve stejném buildu (`MetadataReaders` 6 proti 1): shrnutí 177–184 na 48–53 ms
(3,4–3,8x), detail 296 na 166 ms (1,78x), výstup identický
(`count=81 logoCache=81 logoHits=81`). Stejný sken volá i privilegovaný worker
(`apps`). RCW `Package` je agile (113 čtení z poolových vláken, 0 selhání).
Zamítnuto: `FindPackage()` ve zpětné kontrole odebrání (čte se jen
`Id.FullName`, 3,1 ms pro 81 balíčků) a plán dvojitého čtení zásady Obchodu,
který je native už od dávky 47. Build bez chyb, CoreTests 116/116,
QualityTests 43/43, `Spanky.NativeCore.dll` beze změny
(`01CB60C5...0126`).

**Dřívější hotové (dávka 55-59).** `SaveOriginalAsync` přešel na
`SaveOriginalsAsync`: transakce zapsala zálohu celého 34kb souboru zvlášť pro
každou hodnotu, teď jednou (šest hodnot 12,66 ms proti 1,55 ms, dvanáct míst).
Rollback zachován: výjimka uprostřed captury nejdřív uloží to, co už bylo
pořízeno. Dávka 55 předává jeden výčet jmen hodnot do strážní kontroly vlastníka
(1,97x).

**Vydáno a nasazeno (17.65.0).** Striktní brána RELEASE_OK 134,62 s, kompakt
46,93 MB s SHA `C6949AD21C5EEAB608B76DE19D3B86156E4B8B06D1902D18C8B86B2F2B07DF20`
ověřeným proti výstupu brány, instalace `--silent-install` přes UAC. Po instalaci:
EXE 17.65.0.0, HKLM DisplayVersion 17.65.0, nativní DLL hash shodný s branou.

**Proč dál nic portovat nemá smysl (dávka 56-59, čísla):** bodové nativní
čtení v inspektorech GTweak 0,90x (602,7 managed proti 669,2 native);
registrační zápis idempotentně 6,7 mikrosekundy, čtení 6,8, otevření klíče
10,8 - proti 1 550 mikrosekundám za jediné durabilní psaní souboru. 190 ms
sidebaru (medián ze 171 startů) je samotné tvoření ovládacích prvků WinUI,
ikony i štětce už jsou ve sdílené cache. Spawnů zbývá 4krat powercfg jako
text guardu, po jednom pnputil, netsh, bcdedit - všechna skriptová nebo
zakázaná poloha.

**Další krok:** dávka 60 leží ve zdroji i v bloku CHANGELOG 17.66.0, ale
dosud neběžela striktní brána ani instalace. Po vydání změřit, zda studený
detail inventáře (81 chybějících log, 775 ms) stojí na WinRT čteních nebo na
souborových testech; měnit jen bezpečné vratné body bez živých zásahů do
systému a bez nové diagnostiky v UI.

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
