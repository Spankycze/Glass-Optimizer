# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~13:40 (Spankyvole), živý gate `get-live-project-state.ps1 -AsJson`:
`SourceVersion 17.64.0`, `VerifiedReleaseVersion 17.63.0`, `InstalledVersion 17.63.0.0`,
`SourceHasUnreleasedChanges=true` (jen tento handoff, `WORK_PROGRESS.md` a `.ai-state`).

**Dávka 48 = 17.63.0.** `PerformanceProfilesService` otevíral
`SYSTEM\CurrentControlSet\Control\Power\PowerSettings\<sub>\<setting>` a
`...\Power\User\PowerSchemes\<guid>\<sub>\<setting>` plnou cestou od `HKLM` pro každé
nastavení zvlášť. `IsPowerSettingSupported`, `TryReadPlanAcValueFromRegistry` a
`VerifyPowerValuesBatchAsync` teď berou otevřeného rodiče jako parametr a list otevírají
relativně; rodič se drží jednou za průchod (`PowerSettingsRoot`, `PowerSchemesRoot`).
Read-only harness: `POWER pairs=26 deepMs=1,873 relativeMs=0,921` = 2,03x a
`POWER_PARITY pairs=189 differs=0` - existence i `ACSettingIndex` shodné. Neotevřený
rodič dává tutéž negaci jako selhané hluboké otevření, `VerifyPowerValuesBatchAsync`
při chybějícím schématu hodí celou dávku do fallbacku jako dřív. Žádné nové ABI
(crate 13.8.0, `spanky_native_version()=0x000D2D00`), žádný zásah do živého plánu.

**Změřeno a záměrně nepoužito:** sdružení 16 detekcí kontextového menu pod 6 rodičů
(`MENU verbs=16 groups=6 deepMs=0,498 groupedMs=0,309` = 1,61x, `MENU_PARITY same=True`)
ušetří 0,2 ms na čtení, ale vyžadovalo by polohovou mapu 16 cest do 16položkového
`ContextMenuStateSnapshot`. Přínos pod prahem, riziko záměny verdiktů nad ním.

**Měřicí doktrína (dávka 44, platí i dál):** A/B proti kódu, který aplikace volá.
`SHAPE_NAMES` (managed enumeruje `GetValueNames()`) 9,0x = ANO; `SHAPE_DEEP` 1,1x,
`SHAPE_CHILD` 0,3-0,7x a `SHAPE_MULTI` 0,4x = NE. PowerShell P/Invoke harness neměří
produkci (wrapper má cached hint, harness dva volání + `AllocHGlobal` + UTF-8 decode) -
takové změny dokládej verdikty, ne časy. Držený rodič se měří proti stejné hloubce
volání, ne proti `Split-Path` verzi, která čas žere v parse cesty.

Brána 17.63.0: `RELEASE_OK total=134,68s`, 43/43 a 24/24, tamper, pinned-hash a
scoped-rollback brány OK. Kompakt 46,92 MB SHA
`54E8F92A10C6DC6571447E6A059347BE2847596FC2DC4BC1C9332D74C9E0CF46` (ověřeno
`Get-FileHash`), instalace `--silent-install` přes UAC s `EXIT=0`:
`EXE_FILE=17.63.0.0`, `HKLM SpankyhoOptimizer = 17.63.0`, `Spanky.NativeCore.dll`
`12683FA6F335AEB3…` - tatéž DLL jako 17.62.0, protože se v Rustu nic neměnilo.
V bráně nezávažná `MSB3030` (`runtime-host-publish`, `selfContainedBuilt=false`) - hlásit.
Dávky 45-47 (`17.60.0`-`17.62.0`): USB `Device Parameters` z rodiče, audio
`FxProperties` z kořene, Store bodové čtení - detaily v `WORK_PROGRESS.md`.

- **EOL past (dávka 45):** po úpravě konce řádku jsem špatně spočítal bajty a do commitu
  `8713b81` se dostala duplicitní `}`; chytila to až striktní brána jako `CS1022` přes
  `SpankyhoOptimizer.Core`. Po každé úpravě EOL: `git diff --numstat` + kompilace, pak commit.
- Python zápis: normalizovat na `\n`, joinovat `\r\n`, pak ověřit
  `count("\r\n") == count("\n")`; raw string pro Windows cesty. Nahrazením přes heredoc
  lze zavést dvojznakovou náhradu za písmeno s diakritikou, proto kontrola `ord(c) < 0x251` a regex na
  latinku bez diakritiky před i po zápisu.
- Cizí dirty soubor: filtrovat celé hunky, ne `-U3`; blob skládat substitucí nad
  `git cat-file blob HEAD:<path>`. `git status --porcelain` zde lže (content filters)
  -> `git diff --numstat`; cizí práce přibývá během relace, dirty sadu kontrolovat těsně
  před stage. Výpis `dotnet test` je česky (`Úspěšné!`), grep `Passed!` vrací prázdné.
- Prázdný výstup nástroje není selhání; seznam cílů k úpravě je vždy výstup příkazu,
  nikdy paměti - po resume i po kompakti inventuru opakovat od nuly.
- Instalační adresář je `C:\Program Files\Spankyho Optimizer` S MEZEROU; hlavní exe
  `SpankyhoOptimizer.exe`; v Bash volat `powershell.exe` s SingleQuotedString, jinak
  `$p` expanduje na prázdné a `pwsh` parametr skriptu je nutný přes `-File`, ne `-Command`.

**Neměnit:** čtyři `Never` v power plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
`SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE` na AC) v `PerformanceProfilesService` i
v `PowerPlanGuardService.BuildGuardScript`; žádná diagnostická UI; CoreTests allowlist
9 souborů / 116 testů a QualityTests 43; `Contracts.cs`, `MainWindow.Workloads.cs`,
`HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`.
Cizí rozpracovaná práce (nestagetovat): `SystemRepairDiagnosticsService.cs`,
`WindowsModernizerService.cs`, `WindowsModernizerService.Part03.cs`, `MainWindow.Startup.cs`,
`UsbHidInventoryService.cs`.

**Další krok:** read-only plocha mimo GTweak/Debloater je vyčerpaná (dávky 45-48).
Zbývají mutate cesty a nástrojová volání, která už NativeCore volají jako fallback
(např. `powercfg /getactivescheme` v `CleanupDuplicatePowerPlansAsync`); bez nového ABI
nedělají. Debloater/GTweak má uživatel prioritou až úplně nakonec.
