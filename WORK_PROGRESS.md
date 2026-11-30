## 17.173.0 - síťová analýza odstraněna, účet API zprovozněn, 30. 11. 2026

### Živý stav

- Live gate 30. 11. 2026 v 19:51 (+01:00): Source `17.173.0`, VerifiedRelease
  `17.172.0`, Installed `17.172.0.0`; `SourceHasUnreleasedChanges=true`.
- Ověřený desktop installer má SHA256
  `0273F7C48092D8A8138004CA1FADF7F61DA767CAD4C80F261F23D53AA49B1053`
  (47,82 MB, FileVersion `17.172.0.0`, HKLM `17.172.0`).

### Poslední změna

- **17.173.0 odstraněná vrstva síťové analýzy:** z `AdvancedCenterService` jsou pryč
  rekord `NetworkAnalyzerStatus`, pět cache polí (`_networkCache`, `_networkCacheAt`,
  `NetworkGate`, `_networkInFlight`, `_networkGeneration`) a reset
  `InvalidateNetworkAnalyzer`. Tři jeho volání (dvě v `DnsProfileService`, jedno v
  `SystemInsightService.InvalidateNetwork`) byla jediná zbývající práce mrtvé cache;
  `InvalidateNetwork` současně ztrácí nepoužitý parametr `invalidateAnalyzer` a oba
  volající, kteří předávali `false`, chovají se identicky. Odebráno 22 řádků,
  přepsány 3 signatury/volání.
- **17.173.0 účet publikovaného API:** `quality-reviewed-api-retirements.txt` má
  495 záznamů a všechny jsou přesnými řádky baseline (57 zkrácených přepsáno,
  5 řádků mimo Core povrch ponecháno jako komentář, 181 doplněno: 110 mrtvých typů,
  71 jen změněných signatur). `api-compat-gate.ps1` teď končí
  `API_COMPAT_OK unreviewed=0 reviewedRetirements=495 added=133`, exit `0`.
- **17.172.0 vydán a nainstalován:** strict brána `RELEASE_OK total=120,48 s`
  (end-to-end `145,00 s`), `VERSION_BUMP_OK 17.172.0 -> 17.173.0`, instalátor
  `0273F7C4…B1053`. První pokus selhal na exit `32`: brána zakládala fixtury
  instalátoru v `$env:TEMP`, které přesměrovává `dev-perf-env.ps1`, ale zvýšený
  podprocess je ověřoval proti vlastnímu `GetTempPath()` a fail-closed je zamítl.
  Oprava `3f518cb` přesunula fixtury do reálného uživatelského TEMP; izolace
  instalátoru se neměnila. Instalace přes Compact `--silent-install`: EXE
  `17.172.0.0`, HKLM `17.172.0`, Program Files DLL `1 053 696 B` se SHA256
  `64F0E42D…903E4` shodnou s `src\SpankyhoOptimizer\Native`. Commity `24ce2e8`,
  `57723f5`, `3f518cb`, record `ae90ed9`; push, PR a merge zatím nikdo nežádal.
- **17.172.0 mrtvý kód:** 1 444 řádků a 61,3 KB v 64 souborech, včetně celého
  `ShellToolkitService.cs` (542 řádků, jediná vazba byla vlastní deklarace) a
  95 členů v HEAD-čistých souborech (winget toolkit, náhledy kurzorů, LianLi
  efekty, NIC detaily, watchdog smyčka, mrtvé konstanty AI politik,
  `ProcessRunner.StartBackground/StartManaged`, cache counter). Skan přes `src`,
  `tools`, `devtools` a kořenové skripty počítal i řetězce a `nameof`;
  `WindowsActions.ClearTempAsync` mazala celý USER TEMP bez limitu.
  `RestoreBalancedPowerPlanAsync`, `ClearFileDialogHistory` a
  `RestoreUiBaselineAsync` zůstávají: jsou to plánované cesty návratu.
- **17.172.0 urychlení `dir_walk`:** rekurzivní průchod pro agregovaný rozměr
  adresáře (`spanky_get_directory_usage_utf8`, stávající export, žádné nové ABI)
  expanduje frontu adresářů až `WALK_WORKERS = 4` čtenáři přes
  `std::thread::scope` a `Queue` s `Mutex`/`Condvar`; malá fronta zůstává
  jednovláknová. Součet nezávisí na pořadí návštěvy a strom, v němž čtenář spadl
  nebo byl zrušen, vrací `None`, takže nikdy nevznikne podhlášení. Přechod na
  `FindExInfoBasic` + `FIND_FIRST_EX_LARGE_FETCH` dal jen 0,94–1,41× a byl vrácen.
  Crate `13.89.0`.
- **17.172.0 TEMP sweep:** průchod USER TEMP (`SafeTempCleanupService.Scan`) je
  native-first přes nové ABI `0x000D7E00` a `spanky_sweep_temp_files_utf8`
  (`temp_sweep.rs`, crate `13.88.0`). Jedna `FindFirstFileExW` enumerace nese
  atributy i délku; again-check před smazem a potvrzení po něm zůstaly. Export
  vrací jen počítadla, žádné cesty přes FFI a žádný sizing mód. Managed průchod
  zůstává fallback.
- Ostatní native-first cesty téhož Source: volitelné funkce přes DISM API
  (`dism_features.rs`, `13.87.0`, CIM stále primární), UDP DNS dotaz
  (`0x000D7D00`), ICMP latence (`0x000D7C00`), interrupt inventůra (`0x000D7500`).
- Vývojové a sestavovací cesty směřují na C: přes `%LOCALAPPDATA%\SpankyDevCache`;
  i přímý `build-dev.ps1` načítá `dev-perf-env.ps1`.

### Ověření

- Po odstranění síťové vrstvy: Release build appky `Počet chyb: 0` (35 existujících
  upozornění), CoreTests `116/116`, QualityTests `43/43` (0 selhání),
  `api-compat-gate.ps1` `API_COMPAT_OK` s reálným exit `0` a
  `git diff --ignore-cr-at-eol --numstat` ukazuje zásah jen do pěti zdrojových
  souborů (22 smazaných, 3 přepsané řádky).
- `dir_walk` A/B (`DIRWALK_PARITY_OK trees=5`): `%TEMP%` `3,16×`, registr
  LocalAppData `2,89×` (92 672 souborů / 17 538 adresářů), `pnpm` `2,59×`,
  NuGet `1,01×`, Explorer `0,98×`; TEMP sweep na živém TEMP `96,2×` medián
  (30 001 položek) a sonda `PROBE_PARITY_OK` s 0 DIFF. Delete cesta se ověřovala
  jen na fixture, ne na živém TEMP.
- Rust `cargo test --release` `175/175`, clippy bez varování, fmt čistý; kanonická
  DLL `src\SpankyhoOptimizer\Native` je `1 053 696 B`, SHA256 `64F0E42D…903E4`
  (nativní build není byte-reprodukovatelný). Feature snapshot `3/3`, UDP parity
  `7/7`, C# wrapper `4/4`, `--dns-benchmark-smoke` exit `0`.
- Tepelný no-op build: V: `398,3 ms` proti C: `321,6 ms` (`19,3 %` méně); startup
  smoke `218/229` a `207/216 ms` proti baseline `195/217 ms` – runtime zlepšení
  cache není prokázáno.
- UI ani nastavení Windows se neměnily.

### Otevřeno

- Po commitu cizí práce je **odblokováno** odstranění analýzy PowerShell skriptů:
  `PowerShellCenterService.Part02.cs` má teď v HEAD 878 řádků včetně
  `TryAnalyzeScriptsInProcess`, entry point `AnalyzeScriptsAsync` a rekord
  `ScriptHealthFinding` ale zůstávají bez volajících. Stále jen na výslovný pokyn;
  do účtu pak patří i generované členy obou typů.
- `.ai-state/public-api-core.txt` je vědomě zastaralý: brána hlásí 133 nových
  řádků surface. Sám ji neobnovuj – `-UpdateBaseline` by setřel i důkazy o
  odebraných signaturách, které účet právě chrání.
- Před dalším mazáním porovnej `git show HEAD:<path>` s pracovní kopií: ve stejné
  kopii průběžně commituje jiné sezení a neuložený řádek může být cizí rozpracovaná
  práce. Rozsah členu počítej po znacích a vynechej řetězce – řádek
  `public static X Y { get; } = new[] { … };` je sám vyvážený, takže brace-count
  podle řádků rozsah ukončí příliš brzy. Průkaz čistě delečního zásahu je
  `git diff --ignore-cr-at-eol --numstat` = `0 N`.
- Lov dalšího čtecího backendu je uzavřen měřením: produkční logy ukazují jen
  externí nástroje (`winget.exe` 184×, `powercfg.exe` 6×) a `MAINWINDOW_CTOR`
  `shellMs=59-77` z `~94` ms je konstrukce WinUI vizuálů. `dir_walk` je nejdražší
  průchod a je nativní a paralelní. Zbývající známá velká položka je launch + IPC
  privilegovaného workeru (293-416 ms ze 727 ms pasu) – zásah do bezpečnostního
  modelu, vyžaduje výslovný pokyn.
- Další runtime změna jen po konkrétním důkazu; Gaming plán, FanAgent ani čištěč
  neměly v auditu prokázanou závadu a nebyly měněny.
