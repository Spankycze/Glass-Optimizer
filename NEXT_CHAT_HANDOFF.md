# NEXT_CHAT_HANDOFF

## Živý stav

- Live gate 30. 11. 2026 (po posledním zásahu): Source `17.173.0`,
  VerifiedRelease `17.172.0`, Installed `17.172.0.0`,
  `SourceHasUnreleasedChanges=true`.
- Ověřený desktop installer má SHA256
  `0273F7C48092D8A8138004CA1FADF7F61DA767CAD4C80F261F23D53AA49B1053`
  (47,82 MB, `RELEASE_OK total=120,48 s`).
- Větvi `publish/17.2.0-production`, HEAD `b562510`; po tomto zásahu jsou
  neočekávané změny jen ve třech souborech (dvůj zdroj + CHANGELOG/WORK_PROGRESS).

## Hotovo

- **17.173.0 odstraněná nedostupná analýza PowerShell skriptů:** pryč je entry
  point `AnalyzeScriptsAsync`, `TryAnalyzeScriptsInProcess(Async)`, rekord
  `ScriptHealthFinding`, `ScriptAnalysisGate`, `ScriptAnalysisTimeout`,
  `ResolveScriptAnalyzerBinary`, `EnumerateScriptFiles(Into)` a
  `DisposeScriptAnalyzerCache` – 293 řádků, z toho `0 292` / `0 1` čistě delecí
  zásah do zdrojů. Důkaz mrtvosti: sken `src`, `tools`, `tests`, `devtools` a
  kořenových `.ps1` našel `AnalyzeScriptsAsync` jen ve deklaraci a v dokumentech
  (žádný XAML handler, `nameof`, ani dispatch z řetězce). Sdílené
  `InvokePowerShellMethod`, `GetPowerShellProperty`, `CleanPowerShellMessage`,
  `ReadDeclaredModuleVersion` a `GetConfiguredPowerShellModulePaths` zůstávají,
  protože je volají živé cesty; z `using` ubylo jen `System.Diagnostics`.
  Tím v aplikaci končí jediná cesta, která aktivovala PSScriptAnalyzer.
- **17.173.0 účet publikovaného API:** `quality-reviewed-api-retirements.txt` má
  521 záznamů (495 + 26 za tuto odmazdu), všechny jsou přesnými řádky baseline, a
  `api-compat-gate.ps1` končí `API_COMPAT_OK unreviewed=0
  reviewedRetirements=521 added=133` s exit `0`.
- **17.173.0 síťová vrstva:** rekord `NetworkAnalyzerStatus`, pět cache polí a
  `InvalidateNetworkAnalyzer` jsou pryč (zbývala jen tři volání resetu), včetně
  nepoužitého parametru `invalidateAnalyzer`; oba volající zůstávají se
  `dropPersistent: false` a chovají se stejně. Commity `ddee03f`, `b562510`.
- **17.172.0 vydán a nainstalován:** brána `RELEASE_OK total=120,48 s`,
  `VERSION_BUMP_OK 17.172.0 -> 17.173.0`, Compact `--silent-install` nainstaloval
  EXE `17.172.0.0`, HKLM `17.172.0`, DLL `1 053 696 B` / `64F0E42D…903E4`
  shodnou se zdrojovou. Fix brány `3f518cb`: fixtury instalátoru v reálném
  uživatelském TEMP, ne v redirectovaném `$env:TEMP` (fail-closed exit `32`).
- **17.172.0 mrtvý kód:** 1 444 řádků / 61,3 KB v 64 souborech (celý
  `ShellToolkitService.cs`, 95 členů, `WindowsActions.ClearTempAsync`).
- **17.172.0 výkon:** `dir_walk` má až 4 čtenáře fronty adresářů
  (`std::thread::scope`, `Queue`+`Condvar`, crate `13.89.0`) a TEMP
  sweep je native-first přes ABI `0x000D7E00` / `spanky_sweep_temp_files_utf8`
  (crate `13.88.0`). V témž Source dále platí UDP dotazy (`0x000D7D00`),
  ICMP (`0x000D7C00`), inventura interruptů (`0x000D7500`), DISM fallback a
  vývojová cache na C: v `%LOCALAPPDATA%\SpankyDevCache`.

## Ověření

- Core Release `Počet chyb: 0` (26 upozornění), appka Release `Počet chyb: 0`
  (19 upozornění), CoreTests `116/116`, QualityTests `43/43` (0 selhání),
  `api-compat-gate.ps1` exit `0`, `git diff --check` čistý.
- `dir_walk` A/B (`DIRWALK_PARITY_OK trees=5`): `%TEMP%` `3,16×`, registr
  LocalAppData `2,89×`, `pnpm` `2,59×`, NuGet `1,01×`, Explorer `0,98×`; TEMP
  sweep `96,2×` medián, sonda `PROBE_PARITY_OK` s 0 DIFF.
- Rust `cargo test --release` `175/175`, clippy a fmt čisté; kanonická DLL
  `src\SpankyhoOptimizer\Native` je `1 053 696 B` / `64F0E42D…903E4`.
- Neověřeno záměrně: vizuální stav aplikace (ruční spuštění zakázáno), mazací
  cesta `dir_walk` ověřena jen na fixture, push/PR/merge nebyly požadovány.

## Další krok

- Obsahově hotovo: commitni tuto odmazdu jako `17.173.0` a pokračuj jen na
  konkrétní důkaz. Sken privátních/internal členů s nulovou referencí dal 24
  kandidátů na 3 016 B / 47 řádků a jsou to převážně falešní kandidáti (vlastnosti
  objektových initializátorů, `Stopwatch` lokální proměnné) – mrtvý kód je vyčerpaný.
- Lov dalšího read backendu je uzavřen měřením: `TcpGlobalStateService` má UI
  cestu native-first (`RustNativeCore.TryGetTcpGlobalState`, netsh jen fallback a
  produkce úplného snapshotu), `ProbeWingetHealthAsync` čte verzi aliasu přes
  `TryGetVersionInfo`. Zbývající pomalé věci jsou externí nástroje (`winget list`
  `freshMs` p90 11 374 ms), konstrukce WinUI vizuálů a launch + IPC
  privilegovaného workeru (293–416 ms ze 727 ms pasu) – obojí zásah do
  bezpečnostního modelu, jen na výslovný pokyn.
- Source `17.173.0` je zatím nevydaný; release, instalaci, push, PR a merge
  nedělej bez výslovného pokynu. Před vydáním musí v CHANGELOGu zůstat blok
  `## 17.173.0` a řádek 1 WORK_PROGRESS musí sedět na `SpankyVersion`.
- `.ai-state/public-api-core.txt` je vědomě zastaralý (133 nových řádků surface);
  `-UpdateBaseline` by smazal důkazy o odebraných signaturách, takže ji nespouštěj.
- Před dalším mazáním porovnej `git show HEAD:<path>` s pracovní kopií (jiné sezení
  commituje průběžně) a rozsah členu počítej po znacích bez řetězců. Průkaz čistě
  delečního zásahu je `git diff --ignore-cr-at-eol --numstat` = `0 N`.

## Neměnit

- Žádné nové diagnostiky v UI, změny živého power plánu, registrů, služeb,
  NIC/DNS/MTU/RSS/TCP, firewallu, driverů, prohlížečů ani RAM cleanupu.
- Čtyři AC `Never` ponechat beze změny.
- CoreTests zůstávají 9 zdrojů/116 testů, QualityTests 43; strict bránu neobcházet.
