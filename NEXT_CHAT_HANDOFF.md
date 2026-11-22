# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~13:30 (Spankyvole), živý gate `get-live-project-state.ps1 -AsJson`:
`SourceVersion 17.61.0`, `VerifiedReleaseVersion 17.60.0`, `InstalledVersion 17.60.0.0`,
`SourceHasUnreleasedChanges=true` (jen tento handoff, `WORK_PROGRESS.md` a `.ai-state`).

**Dávka 45 = 17.60.0**, commity `8713b81` + `54bc710` (oprava závorky) + záznamový commit.
Inventura `UsbHidInventoryService.ReadRegistryPowerState` a mutace
`UsbPowerMutationService.DisableDevicePowerSavingLocal` otevíraly `Device Parameters` plnou
cestou od `HKLM` pro každý list, i když rodičovský `aKey` už držely. Teď jeden relativní
segment. Měřeno bez zápisu (103 listů): 3,8 / 5,9 ms proti 2,9 / 3,8 ms = **1,35x až 1,55x**.
Žádné nové ABI: crate 13.8.0, `spanky_native_version()=0x000D2D00`.

**Měřicí doktrína (dávka 44, platí i dál):** A/B proti kódu, který aplikace volá.
`SHAPE_NAMES` (managed enumeruje `GetValueNames()`) 9,0x = ANO; `SHAPE_DEEP` 1,1x,
`SHAPE_CHILD` 0,3-0,7x a `SHAPE_MULTI` 0,4x (snapshot na 2-4 hodnoty) = NE. Read na handleu
otevřené transakce a existence-only sondy zůstávají managed.

Brána 17.60.0: `RELEASE_OK total=132,47s`, `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
`RELEASE_READONLY_CORE_GATE verified=24/24`; CoreTests `116/116`, QualityTests `43/43`.
Kompakt 46,91 MB, SHA `AD8919BE5F6B6CDB050CEBDB1CCE68A21080382F4FF2D717D1E80FE41A06650B`
(přepočteno `hashlib`), instalace `--silent-install` přes UAC: `EXE_FILE=17.60.0.0`,
`HKLM SpankyhoOptimizer = 17.60.0`, `Spanky.NativeCore.dll` v Program Files má shodný hash
jako `src/SpankyhoOptimizer/Native/Spanky.NativeCore.dll` (`12683fa6f335aeb3…`).
V bráně ne-fatální `MSB3030` (`runtime-host-publish`, `selfContainedBuilt=false`) - hlásit, ne mlčet.

- **EOL past (čerstvá):** po úpravě konce řádku v `UsbPowerMutationService.cs` jsem špatně
  spočítal bajty a do commitu `8713b81` se dostala duplicitní `}`. Vlastní build to neukázal,
  chytila to až striktní brána jako `CS1022` přes `SpankyhoOptimizer.Core`. Po každé úpravě
  EOL: `git diff --numstat` + kompilace, pak teprve commit.
- Cizí dirty soubor: filtrovat celé hunky, ne `-U3`; blob skládat substitucí nad
  `git cat-file blob HEAD:<path>` / `git hash-object -w` + `git update-index --cacheinfo`.
  `git status --porcelain` zde lže (content filters) -> `git diff --numstat`.
- `UsbHidInventoryService.cs` obsahuje cizí rozpracovanou konverzi WMI -> NativeCore; Commit
  obsahuje jen můj hunk, pracovní strom zůstal nedotčený.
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
`UsbHidInventoryService.cs` (kromě mého hunku).

**Další krok:** další čistě read-only kandidáti pro nativní bodové čtení nezbývají.
Zbylé dvojnásobné enumerace `GetValueNames()` ve `GTweakPortCatalog.StoreUpdatesTransaction.cs:120/122,199/201`
a `RegistryBackupStore.RestoreOriginalKey.cs:136/137` se dají spojit na jedno pole bez ABI;
GTweak/Debloater jako celek má ale prioritou uživatel až úplně nakonec.
