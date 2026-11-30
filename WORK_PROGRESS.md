## 17.173.0 - mrtvá analýza PowerShell skriptů pryč, účet API 521, 30. 11. 2026

### Živý stav

- Live gate 30. 11. 2026 po těchto změnách: Source `17.173.0`, VerifiedRelease
  `17.172.0`, Installed `17.172.0.0`, `SourceHasUnreleasedChanges=true`,
  instalátor `0273F7C4…B1053`. Na větvi `publish/17.2.0-production`, HEAD
  `b562510`, před tímto zásahem nula špinavých sledovaných souborů.

### Poslední změna

- **17.173.0 odstraněná nedostupná analýza PowerShell skriptů (293 řádků, čistě
  delecí zásah):** z `PowerShellCenterService` je pryč entry point
  `AnalyzeScriptsAsync`, obě interní větve `TryAnalyzeScriptsInProcess(Async)`,
  rekord `ScriptHealthFinding`, `ScriptAnalysisGate`, `ScriptAnalysisTimeout`,
  `ResolveScriptAnalyzerBinary`, `EnumerateScriptFiles`,
  `EnumerateScriptFilesInto` a `DisposeScriptAnalyzerCache`. Důkaz mrtvosti:
  mechanický sken `src`, `tools`, `tests`, `devtools` a kořenových `.ps1` našel
  `AnalyzeScriptsAsync` jen ve vlastní deklaraci a v dokumentech – žádný XAML
  handler, `nameof` ani dispatch z řetězce; `ScriptHealthFinding` žil pouze uvnitř
  této klíčové části. `EnumerateFileSystemInfos` tím v `src` mizí úplně.
  Sdílené `InvokePowerShellMethod` (řádky 200+), `GetPowerShellProperty`,
  `CleanPowerShellMessage`, `ReadDeclaredModuleVersion` a
  `GetConfiguredPowerShellModulePaths` zůstávají – volají je živé cesty. Z `using`
  ubylo jen `System.Diagnostics`; `System.IO` i `System.Text` zůstávají, protože je
  živý kód stále potřebuje (`UTF8Encoding` hlásí kompilátor). Jde o jedinou
  zbývající cestu, která v aplikaci aktivovala PSScriptAnalyzer.
- **17.173.0 účet publikovaného API:** `quality-reviewed-api-retirements.txt` má
  521 záznamů (předtím 495), všech 26 nových řádků za odmazdu skriptů – typ,
  konstruktor, 18 generovaných členů a signature `AnalyzeScriptsAsync` – je
  přesnými řádky baseline. `api-compat-gate.ps1` končí `API_COMPAT_OK
  unreviewed=0 reviewedRetirements=521 added=133`, exit `0`.
- **17.173.0 síťová vrstva:** rekord `NetworkAnalyzerStatus`, pět cache polí a
  `InvalidateNetworkAnalyzer` jsou pryč (3 volání resetu byla jediná zbývající
  práce cache); `SystemInsightService.InvalidateNetwork` ztratil nepoužitý parametr
  `invalidateAnalyzer`. Commity `ddee03f` a `b562510`.
- **17.172.0 vydán a nainstalován:** brána `RELEASE_OK total=120,48 s`,
  `VERSION_BUMP_OK 17.172.0 -> 17.173.0`, instalátor `0273F7C4…B1053`, EXE
  `17.172.0.0`, HKLM `17.172.0`, Program Files DLL `1 053 696 B` /
  `64F0E42D…903E4`. První pokus padl na exit `32` (fixtury brány v redirectovaném
  TEMP), oprava `3f518cb` je přesunula do reálného uživatelského TEMP.
- **17.172.0 mrtvý kód:** 1 444 řádků / 61,3 KB v 64 souborech (celý
  `ShellToolkitService.cs`, winget toolkit, náhledy kurzorů, LianLi efekty, NIC
  detaily, watchdog, `ProcessRunner.StartBackground/StartManaged`).
  `RestoreBalancedPowerPlanAsync`, `ClearFileDialogHistory` a
  `RestoreUiBaselineAsync` záměrně zůstávají jako cesty návratu.
- **17.172.0 urychlení `dir_walk`:** `spanky_get_directory_usage_utf8` expanduje
  frontu adresářů až `WALK_WORKERS = 4` čtenáři přes `std::thread::scope`
  (`Queue` + `Mutex`/`Condvar`), malá fronta zůstává jednovláknová; zrušený strom
  vrací `None`, takže nigdy nevznikne podhlášení. `FindExInfoBasic` +
  `FIND_FIRST_EX_LARGE_FETCH` dal jen 0,94–1,41× a byl vrácen. Crate `13.89.0`.
- **17.172.0 TEMP sweep:** průchod USER TEMP je native-first přes ABI
  `0x000D7E00` a `spanky_sweep_temp_files_utf8` (`temp_sweep.rs`, crate
  `13.88.0`); žádné cesty přes FFI, žádný sizing mód, again-check i potvrzení po
  smazání zůstávají. Ostatní native-first cesty téhož Source: DISM volitelné funkce
  (`13.87.0`), UDP DNS dotaz (`0x000D7D00`), ICMP latence (`0x000D7C00`),
  inventura interruptů (`0x000D7500`).
- Vývojové a sestavovací cesty míří na C: přes `%LOCALAPPDATA%\SpankyDevCache`;
  i přímý `build-dev.ps1` načítá `dev-perf-env.ps1`.

### Ověření

- Core Release build `Počet chyb: 0` (26 upozornění), appka Release build
  `Počet chyb: 0` (19 upozornění), CoreTests `116/116` a QualityTests `43/43`
  (0 selhání), `git diff --check` čistý.
- `git diff --ignore-cr-at-eol --numstat` pro zdroj: `0 292` v
  `PowerShellCenterService.Part02.cs` a `0 1` v `PowerShellCenterService.cs`,
  tedy žádný připsaný řádek kromě dokumentů.
- Rust `cargo test --release` `175/175`, clippy bez varování, fmt čistý; kanonická
  DLL `src\SpankyhoOptimizer\Native` je `1 053 696 B` / `64F0E42D…903E4`
  (nativní build není byte-reprodukovatelný).
- `dir_walk` A/B (`DIRWALK_PARITY_OK trees=5`): `%TEMP%` `3,16×`, registr
  LocalAppData `2,89×`, `pnpm` `2,59×`, NuGet `1,01×`, Explorer `0,98×`; TEMP
  sweep na živém TEMP `96,2×` medián. Delete cesta se ověřovala jen na fixture.
- UI ani nastavení Windows se neměnily; aplikace se nespouštěla.

### Otevřeno

- Lov dalšího read backendu zůstává uzavřen měřením: `TcpGlobalStateService` má
  UI cestu native-first přes `RustNativeCore.TryGetTcpGlobalState` (netsh jen
  fallback a produkce úplného snapshotu), `ProbeWingetHealthAsync` už čte verzi
  přes `TryGetVersionInfo` a `winget --version` běží jen když alias neexistuje.
  Cizí práce na jiné větvi se sem nedostala (bridge commity nejsou v HEAD `b562510`).
- Směs dalších mrtvých členů je vyčerpaná: sken privátních/internal členů s nulovou
  referencí našel 24 kandidátů celkem 3 016 B / 47 řádků a drtivá většina jsou
  falešní kandidáti (vlastnosti objektových initializátorů a `Stopwatch` lokální
  proměnné). Další takový zásah dělej jen s konkrétním důkazem.
- `.ai-state/public-api-core.txt` je vědomě zastaralý (brána hlásí 133 nových
  řádků surface). Sám ji neobnovuj – `-UpdateBaseline` by setřel důkazy o
  odebraných signaturách, které účet chrání.
- Před dalším mazáním porovnej `git show HEAD:<path>` s pracovní kopií: v repozitáři
  průběžně commituje jiné sezení. Průkaz čistě delečního zásahu je
  `git diff --ignore-cr-at-eol --numstat` = `0 N`; rozsah členu počítej po znacích
  a vynechej řetězce.
- Další runtime změna jen po konkrétním důkazu. Největší naměřená zbývající
  položka je launch + IPC privilegovaného workeru (293–416 ms ze 727 ms pasu) a
  `winget` status (`freshMs` p90 11 374 ms) – obojí vyžaduje výslovný pokyn.
