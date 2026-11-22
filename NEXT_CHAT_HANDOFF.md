# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 (Spankyvole), živý gate `get-live-project-state.ps1 -AsJson`:
`SourceVersion 17.69.0`, `VerifiedReleaseVersion 17.68.0`, `InstalledVersion 17.68.0.0`,
`SourceHasUnreleasedChanges=true` (nerozepsaný zdroj je jen bump po bráně).

**Nesouměřitelné skutečnosti:** zdroj 17.69.0, ověřené vydání 17.68.0, instalované
17.68.0.0. Instalovanou verzi určuje výhradně live gate, ne název instalátoru.

**Dávka 62 (uživatelská cache, vydáno jako 17.68.0).** `UserScopedCacheService
.PathFor` skládal cestu ke každému klíči od nuly: `GetInvalidFileNameChars()`
alokuje pokaždé nové pole, 42 `Replace` proběhlo i pro čistá ASCII jména a
adresář cache vcházel z `GetFolderPath` při každém přístupu. Oboje je teď
statické a nahrazovací smyčka běží až po jediném `IndexOfAny` skenu - 0,880 na
0,135 mikrosekundy (6,51x) na 38 volacích místech, výstup pro čisté i poškozené
klíče shodný.

**Zamítnuto měřením, ne odhadem.** `[GeneratedRegex]` proti ručně zavedené
`RegexOptions.Compiled` instanci 0,94x (68,1 proti 23,1 ms na 420 tisících
kontrol); statické `JsonSerializerOptions` 0,99-1,10x a source-gen deserializace
0,96-1,27x oproti reflexi, tedy 4-5 ms za parse malé cache patří studenému JIT;
memoizace `LianLiSlInfinityService.Detect()` 0,29-0,31 ms na celou HID
enumeraci; streamové čtení cache místo `File.Exists` + `ReadAllText` 1,79x na
14 KB ale 0,97x na 41 KB, proto vráceno. Přeskočení zápisu shodného shrnutí by
ořezalo i známku `SavedUtc`, čímž by TTL startovalo od poslední změny místo od
obnovení.

**Vydáno a nasazeno (17.68.0).** Brána RELEASE_OK 131,60 s, end-to-end 157,24 s,
kompakt 46,94 MB SHA
`975E2A58BE0A4A38833CE525DA65BEA511A25C79E13D42904FBD1D27917F0FE9` ověřený u
artifactu i desktop kopie, instalace `--silent-install` přes UAC s EXIT=0. Po
instalaci EXE 17.68.0.0, HKLM DisplayVersion 17.68.0, nativní DLL shodná
(`01CB60C5...0126` - Rust core se letos nemění). CoreTests 116/116,
QualityTests 43/43.

**Proč registry a spawny dál nedávají smysl (dávka 56-59, čísla):** bodové
nativní čtení v inspektorech GTweak 0,90x; registrační zápis idempotentně
6,7 mikrosekundy proti 1 550 mikrosekundám za jediné durabilní psaní souboru;
190 ms sidebaru tvoří samotné ovládací prvky WinUI. Zbývající spawny (4krat
powercfg jako text guardu, po jednom pnputil, netsh, bcdedit) jsou skriptové
nebo zakázané polohy.

**Další krok:** největší zbývající číslo je workr - `Installed-app worker
inventory` 425-1186 ms a `winget` 7,9 s. Rozpad na start procesu, vlastní sken a
přenos payloadu se nedá měřit ani zmenšit, dokud někdo nedokončí cizí rozepsanou
práci ve čtyřech souborech worker protokolu (`WorkerHostService.cs`,
`WorkerMutationService.cs`, `WorkerPayloads.cs`, `WorkerPrivilegePolicy.cs`);
stage se nesmí jich dotknout. V čistých souborech už žádné podsekundové měřitelné
zrychlení nezbylo - další pokusy (regex, serializace, HID memoizace) padly pod
práh. Měnit pouze bezpečné vratné body, bez živých zásahů do systému a bez nové
diagnostiky v UI.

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
`GTweakMaintenanceService.cs`, `SpankyhoOptimizer.Core.csproj`, a celá skupina
worker protokolu (`WorkerHostService.cs`, `WorkerMutationService.cs`,
`WorkerPayloads.cs`, `WorkerPrivilegePolicy.cs`).
