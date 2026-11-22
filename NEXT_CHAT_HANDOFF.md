# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 (Spankyvole), živý gate `get-live-project-state.ps1 -AsJson`:
`SourceVersion 17.70.0`, `VerifiedReleaseVersion 17.69.0`, `InstalledVersion 17.69.0.0`,
`SourceHasUnreleasedChanges=true` (nerozepsaný zdroj je jen bump po bráně).

**Nesouměřitelné skutečnosti:** zdroj 17.70.0, ověřené vydání 17.69.0, instalované
17.69.0.0. Instalovanou verzi určuje výhradně live gate, ne název instalátoru.

**Dávka 63 (transport workeru, vydáno jako 17.69.0).** `WorkerClientService.Escape`
unikalo jen uvozovky. Parser argumentů Windows slučuje běh zpětných látek těsně
před uvozovkou, takže JSON payload s hodnotou končící oddělovačem cesty
(`...\Temp\`) dorazil do workeru zkrácený a jako neplatný JSON - a to i na
elevované cestě přes `PrivilegedProcessRequest`. Nové quoteování zdvojnásobí běhu
před uvozovkou i na konci argumentu. Důkaz reálným round-tripem .NET procesem:
stará cesta převezme 3 z 8 vzorků, nová 8 z 8. 200 tisíc volání 23,2 na 21,0 ms,
tedy bez prodražení. Transportní smoke (output path, cleanup, stream) prošly.

**Vydáno a nasazeno (17.69.0).** Brána RELEASE_OK 136,64 s, end-to-end 162,97 s,
kompakt 46,94 MB SHA
`4868F1859B720E83E63BDF798FA8B5887C8E878DDA2473E682F157A473BF19DA` ověřený u
artifactu i desktop kopie, `--silent-install` přes UAC s EXIT=0. Po instalaci EXE
17.69.0.0, nativní DLL shodná (`01CB60C5...0126` - Rust core se nemění).
CoreTests 116/116.

**Zamítnuto měřením, ne odhadem.** Raný `--worker` dispatch v `Program.Main` před
`Application.Start`: 464 proti 481 ms (min ze 5 běhu týhože buildu), protože
obsluha končí před oknem v obou cestách a `Main` se dosáhne za 64 ms.
`Process.GetProcesses()` za vydaným native snapshotem: 7,0 ms řídicí smyčka
launcheru a 9,1 ms dvě `GetProcessesByName` proti 5,4 ms snapshotu, pod prahem
jednoho kliknutí, a `PriorityClass` potřebuje objekt `Process`. Dřívější
zamítnutí zůstává: `[GeneratedRegex]` 0,94x, statická `JsonSerializerOptions`
0,99-1,10x, source-gen 0,96-1,27x, memoizace LianLi HID 0,29-0,31 ms, streamové
čtení cache 0,97x na 41 KB, memoizace `winget --version` kryje 1,5-2 %.

**Proč se dál nedá portovat (čísla).** Read strana je vyčerpaná: bodové
registrové čtení v inspektorech GTweak 0,90x, registrační zápis idempotentně
6,7 mikrosekundy proti 1 550 mikrosekundám za jediné durabilní psaní souboru,
190 ms sidebaru tvoří WinUI prvky. Zbývající nástrojová volání v čistých
souborech jsou mutace (`fsutil behavior query` vrací efektivní stav kernelu ne
registr, `GetTcpGlobalParameters` kryje jen část `netsh int tcp show global`,
`pnputil /restart-device` nelze ověřit bez živého zásahu). Worker protokol
(`WorkerHostService.cs`, `WorkerMutationService.cs`, `WorkerPayloads.cs`,
`WorkerPrivilegePolicy.cs`) zůstává cizí rozepsaný; pod `src` a `native` je
nyní 242 cizích dirty souborů, `native/Spanky.NativeCore` sám čisté je.

**Další krok:** bezpečné zůstává jen to, co se ověří bez živého zásahu -
správnost transportu, parity čtení a regressní testy. Další dílčí kvantace
se měří exit kódem z `Stopwatch` v sondě, ne stěhováním dispatch; `Start-Process`
wall bezprostředně po rebuildu nafoukne antivirová sken nového exe (1 071 proti
480 ms), takže se pro porovnání používá týž build a týž režim.

- **Konvence souborů:** kontrola `crlf == newline` nepostihne dvojité CR, ověřit
  i to. Po úpravě EOL vždy `git diff --numstat` a kompilace. Python `replace`
  umí zkrátit dokument na hlavičku - po zápisu ověřit velikost a počet sekcí.
  Backtick v `py -c` přes Bash spustí command substitution - dokumentové bloky
  psát nástrojem Edit.
- **Escapování příkazové řádky:** `Replace("\"","\\\"")` nestačí pro data, kde
  jsou zpětné látky běžné (JSON, cesty). Kdykoli příště stavět argumenty řetězce,
  ověřit round-trip skutečným procesem, ne kontrolou řetězce.
- **Harness:** `pwsh` pro `[NativeLibrary]`; výstup `dotnet test` je česky
  (`Úspěšné!`), grep `Passed!` vrací prázdné; prázdný výstup nástroje není
  selhání. `git status --porcelain` zde lže (content filters) - `git diff
  --numstat`; cizí práce přibývá během relace, dirty sadu kontrolovat těsně
  před stage; cizí soubor filtrovat celými hunky, ne `-U3`.
- Instalace: `C:\Program Files\Spankyho Optimizer` (s mezerou), hlavní exe
  `SpankyhoOptimizer.exe`, `$LASTEXITCODE` po RunAs může zůstat prázdný; HKLM
  odinstalační záznam letos nevypisuje `Spanky*` DisplayName, verzi potvrzuje
  live gate a `FileVersionInfo`.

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
`GTweakMaintenanceService.cs`, `SpankyhoOptimizer.Core.csproj`, a celá skupina
worker protokolu (`WorkerHostService.cs`, `WorkerMutationService.cs`,
`WorkerPayloads.cs`, `WorkerPrivilegePolicy.cs`).
