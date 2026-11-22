# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 (Spankyvole), živý gate `get-live-project-state.ps1 -AsJson`:
`SourceVersion 17.71.0`, `VerifiedReleaseVersion 17.70.0`,
`InstalledVersion 17.70.0.0`, `SourceHasUnreleasedChanges=true` (nerozepsaný
zdroj je jen bump po bráně). Instalátor `Glass_Optimizer_Setup_Compact.exe`
46,94 MB SHA `7E804847ED6DE002ECCBCADBCDA2CC48F950FCC0A2E143C93D3526D276F88AB9`.

**Nesouměřitelné skutečnosti:** zdroj, ověřené vydání a instalovaná verze jsou
tři různé skutečnosti; instalovanou verzi určuje výhradně live gate, ne název
instalátoru.

**Dirty je vyřešeno commity, ne zahojením.** Uživatel požaduje nula dirty.
322 sledovaných a 12 nových souborů cizí rozepsané práce šlo do historie
`f4616af` (src), `df25af5` (nástroje), `83aa5b2` (metadata), lokálně a bez
push; žádná práce se zahodila. Výsledek: **žádná skupina soubor už není
zakázaná** - worker protokol, AI služby i `PowerPlanGuardService` jsou
dostupné pro opravy, ale bezpečnostní seznam níže platí pořád.

**Dávka 64 (vydáno jako 17.70.0).** Dvě zjištění z auditu nově uložené práce:
`disconnected-usb-hid-remove` chyběl v `WorkerPrivilegePolicy.PrivilegedActions`
(`WorkerClientService.cs:61` podle něj volí elevated proces, takže
`SetupDiRemoveDevice` mohl bězet neelevovaně), a port
`UiPageCacheBudgetPolicy.SelectEvictions` volal `RequireRuntimePolicy()` jenž
hází, přestože evikce běží přímo v navigaci (`MainWindow.Lifecycle.cs:62`,
`:221`) bez `try/catch` - řízené selhání nativního jádra by shodilo aplikaci.
Původní managed výběr existoval (commit `1c4814b`) a port ho smazal, proto je
obnoven jako fallback za nativní první cestou. Parita: 40 000 náhodných
inventur, 0 rozdílů. Měření: 200 000 volání 688 ms nativně proti 179 ms
managed (3,44 proti 0,90 µs) - tahle konverze neurychluje, zůstává pro
jednotnost.

**Testy po tomto cyklu.** Brána běžela CoreTests 24/24 (povinná read-only
pravidla) a QualityTests 43/43; chybějících 92 power-plan regresí bylo doplněno cíleně `dotnet test
tools/CoreTests -c Release --filter
PowerPlanInventoryRowSafety207Tests|DuplicatePowerPlanCleanupPreflight203Tests|
PerformanceApplyPowerPreflight204Tests` => 92/92. Dohromady 116/116.

**Zamítnuto, ne odhadem.** Naivní escapování v `PowerShellRunner.cs:18` a
`SpicetifyService.cs:508` je nedosažitelné (cesta musí končit `.ps1`, název
tématu je jméno adresáře). `schtasks /TR` v `PowerPlanGuardService.cs:75` se
nemění - střeží čtyři `Never` a bez živého zásahu do Task Scheduleru se nedá
ověřit. Read strana portu je vyčerpaná: GTweak point-read 0,90x, zápis do
registru 6,7 mikrosekundy proti 1 550 mikrosekundám za durabilní zápis souboru,
190 ms sidebaru tvoří WinUI prvky.

**Další krok:** jen to, co se ověří bez živého zásahu - správnost transportu,
parity čtení, regressní testy. Kvůli čistému tree lze konečně dokončit i
zbývající cizí nedokončené větve (např. `disconnected-usb-hid-remove` nemá
žádného volajícího, jen obsluhu a payload).

- **Měření:** exit code napojené roury lže - `pwsh ... | tail` vrací 0 i když
  skript hodil výjimku; rozhoduje `RELEASE_OK` / `FAIL` ve výstupu.
  `Start-Process` wall bezprostředně po rebuildu nafoukne antivirová sken
  nového exe (1 071 proti 480 ms), takže se porovnává týž build a týž režim a
  fázový čas se vrací exit kódem ze `Stopwatch` v sondě.
- **Harness:** `pwsh` pro `[NativeLibrary]`; PS↔C# binding `List<ValueTuple>`
  oproti `List<(string, DateTime)>` hazí NullReference - veškerou logiku i
  časování psát dovnitř `Add-Type` třídy. Výstup `dotnet test` je česky
  (`Úspěšné!`), grep `Passed!` vrací prázdné; prázdný výstup nástroje není
  selhání.
- **Soubory:** kontrola `crlf == newline` nestačí, po python zápisu ověřit i
  `crcr`, `repl`, velikost a počet sekcí. Převod na CRLF musí nahradit
  **vnitřní** `\n`, ne jen přidat jeden na konec. Backtick v `py -c` přes Bash
  spustí command substitution - dokumentové bloky psát nástrojem Edit.
  `git status --porcelain` zde lže (content filters) - `git diff --numstat`;
  cizí práce přibývá během relace, dirty sadu kontrolovat těsně před stage.
- Instalace: `C:\Program Files\Spankyho Optimizer` (s mezerou), hlavní exe
  `SpankyhoOptimizer.exe`, `$LASTEXITCODE` po RunAs může zůstat prázdný; HKLM
  odinstalační záznam letos nevypisuje `Spanky*` DisplayName.

**Neměnit:** čtyři `Never` v power plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO
VIDEOIDLE`, `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE` na AC) v
`PerformanceProfilesService` i v `PowerPlanGuardService.BuildGuardScript`;
žádná diagnostická UI; CoreTests allowlist 9 souborů / 116 testů a
QualityTests 43; `Contracts.cs`, `MainWindow.Workloads.cs`,
`HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`,
`WindowsModernizerService.Part03.cs`.
