# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~13:20 (Spankyvole), živý gate `get-live-project-state.ps1 -AsJson`:
`SourceVersion 17.63.0`, `VerifiedReleaseVersion 17.62.0`, `InstalledVersion 17.62.0.0`,
`SourceHasUnreleasedChanges=true` (jen tento handoff, `WORK_PROGRESS.md` a `.ai-state`).

**Dávka 47 = 17.62.0**, commit `18158ec`. `GTweakPortCatalog.StoreUpdatesTransaction`
volal nad otevřeným klíčem `GetValueNames()` (dvakrát za sebou v detekci), `GetValueKind()`
a `GetValue()`. `InspectStoreOriginal` i `DetectStoreUpdatesDisabledAsync` teď berou
existenci, typ i data z `RustNativeCore.TryReadRegistryValue`; kontrola před smazáním
klíče stačí jednu enumeraci. Absenci klíče export neohlásí, volající padá na managed
cestu. Ověřeno syrovými odpověďmi, ne časováním. Žádné nové ABI: crate 13.8.0,
`spanky_native_version()=0x000D2D00`.

**Dávka 46 = 17.61.0** (`d794cc9` + `53664a3`): `AudioEnhancementsTweakService.
EnumerateEndpoints` otevíral `<id>\FxProperties` plnou cestou od `HKLM` a
`RegistryBackupStore.RestoreOriginalKey` volal `GetValueNames()` dvakrát za sebou. Teď
relativní otevření z drženého audio kořene a jedny pole jmen. Měřeno bez zápisu
(14 endpointů): 0,56 / 1,14 ms proti 0,39 / 0,43 ms = méně volání, ne měřitelné zrychlení.

**Měřicí doktrína (dávka 44, platí i dál):** A/B proti kódu, který aplikace volá.
`SHAPE_NAMES` (managed enumeruje `GetValueNames()`) 9,0x = ANO; `SHAPE_DEEP` 1,1x,
`SHAPE_CHILD` 0,3-0,7x a `SHAPE_MULTI` 0,4x (snapshot na 2-4 hodnoty) = NE. Read na handleu
otevřené transakce a existence-only sondy zůstávají managed. Dávka 47 navíc:
PowerShell P/Invoke harness neměří produkci (wrapper má cached hint, jeden teplý volání,
harness dva + `AllocHGlobal` + UTF-8 decode) - takové změny dokládej verdikty, ne časy.

Brána 17.62.0: `RELEASE_OK total=136,81s`, `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
`RELEASE_READONLY_CORE_GATE verified=24/24`, tamper, pinned-hash a scoped-rollback brány OK.
Kompakt 46,92 MB SHA `DF987BC151D97C766524706C6BAF6012A827D74E9D5897C2E90BB41F53F878C1`
(přepočteno `hashlib`), instalace `--silent-install` přes UAC: `EXE_FILE=17.62.0.0`,
`HKLM SpankyhoOptimizer = 17.62.0`, `Spanky.NativeCore.dll` v Program Files má shodný hash
jako `src/SpankyhoOptimizer/Native/Spanky.NativeCore.dll` (`12683fa6f335aeb3…`).
V bráně nezávažná `MSB3030` (`runtime-host-publish`, `selfContainedBuilt=false`) - hlásit, ne mlčet.

- **EOL past (dávka 45):** po úpravě konce řádku jsem špatně spočítal bajty a do commitu
  `8713b81` se dostala duplicitní `}`; chytila to až striktní brána jako `CS1022` přes
  `SpankyhoOptimizer.Core`. Po každé úpravě EOL: `git diff --numstat` + kompilace, pak commit.
- Cizí dirty soubor: filtrovat celé hunky, ne `-U3`; blob skládat substitucí nad
  `git cat-file blob HEAD:<path>` / `git hash-object -w` + `git update-index --cacheinfo`.
  `git status --porcelain` zde lže (content filters) -> `git diff --numstat`.
- Python zápis musí joinovat explicitně `\r\n`; Windows cesty v řetězci jen jako raw string.
- Prázdný výstup nástroje není selhání; seznam cílů k úpravě je vždy výstup příkazu (`grep -rl`),
  nikdy paměti - po resume i po kompakti inventuru opakovat od nuly.
- Instalační adresář je `C:\Program Files\Spankyho Optimizer` S MEZEROU; hlavní exe
  `SpankyhoOptimizer.exe`; `$LASTEXITCODE` po `Start-Process -Verb RunAs` může zůstat prázdný.

**Neměnit:** čtyři `Never` v power plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
`SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE` na AC) v `PerformanceProfilesService` i
v `PowerPlanGuardService.BuildGuardScript`; žádná diagnostická UI; CoreTests allowlist
9 souborů / 116 testů a QualityTests 43; `Contracts.cs`, `MainWindow.Workloads.cs`,
`HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`.
Cizí rozpracovaná práce (nestagetovat): `SystemRepairDiagnosticsService.cs`,
`WindowsModernizerService.cs`, `WindowsModernizerService.Part03.cs`, `MainWindow.Startup.cs`,
`UsbHidInventoryService.cs`.

**Další krok:** read-only kandidáti mimo GTweak/Debloater funkční plochu jsou vyčerpány
(dávky 45-47). Hledat smysl má v mutate cestách, kde už je NativeCore nasazen, a v nástrojových
voláních - bez nového ABI. Debloater/GTweak má uživatel prioritou až úplně nakonec.
