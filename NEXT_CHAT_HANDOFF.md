# NEXT_CHAT_HANDOFF

## Živý stav

- Live gate 30. 11. 2026 ve 20:41: Source `17.173.0`,
  VerifiedRelease `17.172.0`, Installed `17.172.0.0`.
- Ověřený desktop installer má SHA256
  `0273F7C48092D8A8138004CA1FADF7F61DA767CAD4C80F261F23D53AA49B1053`
  (47,82 MB, `RELEASE_OK total=120,48 s`).
- `SourceHasUnreleasedChanges=true`; Source `17.173.0` zatím není vydaný.

## Hotovo

- **17.172.0 fix brány `3f518cb`:** testovací fixtury instalátoru se zakládají v
  reálném uživatelském TEMP, ne v `$env:TEMP` přesměrovaném `dev-perf-env.ps1`.
  Zvýšený podprocess je ověřoval proti vlastnímu `GetTempPath()` a fail-closed
  je zamítl (exit `32`); izolace instalátoru zůstala beze změny.

- **17.172.0 kandidát „analýza PowerShell skriptů" vrácen zpět:**
  `PowerShellCenterService.AnalyzeScriptsAsync` a `ScriptHealthFinding` mají nula
  volajících a entry point je i v HEAD, tedy mrtvé. Vnitřní PSScriptAnalyzer
  engine (`TryAnalyzeScriptsInProcess`, `ResolveScriptAnalyzerBinary`,
  `EnumerateScriptFiles[Into]`, `DisposeScriptAnalyzerCache`, `ScriptAnalysisGate`)
  ale v HEAD není – HEAD má `PowerShellCenterService.Part02.cs` na 437 řádcích
  proti 878 v pracovní kopii, šlo tedy o neuloženou cizí práci. Odebráno bylo 292
  řádků z toho 270 cizích; oba soubory jsou byte-přesně obnoveny z lokální
  historie Qoder a pět záznamů vymazáno z
  `quality-reviewed-api-retirements.txt` (zůstává `ClearTempAsync`, ten byl čistě
  HEAD). Odstranění se udělá až po uložení cizí práce nebo na výslovný pokyn.
- **17.172.0 odebraný mrtvý kód:** skan přes `src`, `tools`, `devtools` a kořenové
  skripty (počítal i řetězce a `nameof`) vyřadil 1 444 řádků a 61,3 KB v 64
  souborech: celý `ShellToolkitService.cs` (542 řádků, žádná vazba mimo vlastní
  deklaraci), 95 členů v HEAD-čistých souborech (winget toolkit, náhledy
  kurzorů, LianLi efekty, NIC detaily, watchdog smyčka, mrtvé konstanty AI
  politik, `ProcessRunner.StartBackground/StartManaged`, cache counter) a
  `WindowsActions.ClearTempAsync`, jež bez volajících mazala celý USER TEMP bez
  24 h limitu a bez ochrany cache adresářů. 68 záznamů v
  `quality-reviewed-api-retirements.txt` (304 řádků).
- **17.172.0 urychlení `dir_walk`:** frontu adresářů v rekurzním průchodu pro
  agregovaný rozměr adresáře (`spanky_get_directory_usage_utf8`, stávající
  export, žádné nové ABI) nyní expanduje až 4 čtenáři přes `std::thread::scope`
  a `Queue` s `Condvar`; malá fronta zůstává jednovláknová. Součet je
  nezávislý na pořadí návštěvy a při pádu čtenáře nebo zrušení průchod vrací
  `None`, takže volající drží svůj výsledek a nikdy nevznikne podhlášení.
  Varianta `FindExInfoBasic` + `FIND_FIRST_EX_LARGE_FETCH` byla změřena na
  0,94–1,41× a vrácena. crate `13.89.0`.
- **17.172.0 TEMP sweep:** průchod USER TEMP (`SafeTempCleanupService.Scan`) je
  native-first přes nové Rust ABI `0x000D7E00` a export
  `spanky_sweep_temp_files_utf8` (`temp_sweep.rs`, crate `13.88.0`). Jedna
  `FindFirstFileExW` enumerace nese atributy i délku, odpadá dvojí zjišťování
  metadat na soubor; again-check před smazáním i potvrzení po smazání zůstaly.
  Managed průchod je beze změny fallback. UI, API ani nastavení Windows se
  nemění.
- Volitelné Windows funkce mají native-first DISM API fallback v Rustu přes
  stávající export (CIM zůstává primární, crate `13.87.0`).
- `DnsBenchmarkService.QueryUdpAsync` je native-first přes ABI `0x000D7D00` a
  `spanky_try_dns_udp_query` (`std::net::UdpSocket`, IPv4 i IPv6,
  `ArrayPool<byte>` a span parser); managed `UdpClient` fallback zůstává pro
  starý core. Ve stejném Source jsou ICMP latence (`0x000D7C00`) a interrupt
  inventůra (`0x000D7500`).
- Vývojové a sestavovací cesty jsou na C: v
  `%LOCALAPPDATA%\SpankyDevCache`; přímý `build-dev.ps1` je nyní zapojuje stejně
  jako ostatní build skripty. NuGet package store ani výstupní cesty projektu
  se nemění.

## Ověření

- Finální NativeCore DLL (po urychlení `dir_walk`, crate `13.89.0`):
  `1 053 696 B`, SHA256
  `64F0E42DB869B4D2AAB34417C762B7AEB0FD9EC999EB7002C577FBEA99E903E4` v
  `src\SpankyhoOptimizer\Native`. Kopie ve `bin\Release\net11.0…win-x64`
  ještě drží předchozích `1 048 064 B` a osvěží je až další build.
- `dir_walk` A/B proti DLL před urychlením, `DIRWALK_PARITY_OK trees=5`:
  `%TEMP%` `85,9 → 27,2 ms` = `3,16×`, registr LocalAppData
  `941,9 → 325,5 ms` = `2,89×` (92 672 souborů / 17 538 adresářů), `pnpm`
  store `2,59×`, NuGet `1,01×` a Explorer `0,98×`; řádky se shodují a každá
  DLL je vrací stabilně.
- `devtools/probe-temp-sweep-native.ps1` tiskne `PROBE_PARITY_OK`
  (preview `30,4` vs `4,9 ms`, clean `80,7` vs `52,7 ms`, 0 DIFF, ochranné
  adresáře a junction zachovány, opakovaný native clean `15 0 0 6 0 0 0 0`).
  `cargo test --release` `175/175`, clippy a fmt čisté, CoreTests `116/116`,
  QualityTests `43/43`, Release build appky `0` chyb. Původní blob
  `dir_walk.rs` je CRLF, proto je soubor po úpravě zpět v CRLF.
- Feature parity `3/3`: `VirtualMachinePlatform=1`, `HypervisorPlatform=2`,
  `SMB1Protocol=2`. CIM-primary medián `597,36 ms` oproti baseline `593,13 ms`;
  DISM fallback `756,25 ms` proti procesovému baseline `1 850,37 ms`.
- UDP parity `7/7`, C# wrapper `4/4`, IPv4 i IPv6; dočasná sonda smazána.
- `--dns-benchmark-smoke` exit `0`: `total=24 alive=15 best=Cloudflare`,
  `avgMs=3,6 elapsedMs=2342`.
- Debug build `17.172.0`, CoreTests `116/116` a QualityTests `43/43` prošly.
- Tepelný no-op build: V: medián `398,3 ms`, C: `321,6 ms` (`19,3 %` méně).
  Přímý `build-dev.ps1 -ForceBuild` skončil `0` chybami a použil C: cache.
- Startup smoke po změně: medián/p95 `218/229 ms`, opakovaný `207/216 ms`;
  baseline `195/217 ms`. Cache není prokázaným runtime zrychlením.
- Cílený whitespace check prošel. UI ani nastavení Windows se neměnily.

## Další krok

- Před dalším mazáním „mrtvého" kódu porovnej u každého souboru
  `git show HEAD:<path>` s pracovní kopií: ve stejné kopii průběžně commituje
  jiné sezení (`134a462 Remove verified dead C# and RuntimeHost code`, 67 špinavých
  souborů) a neuložený řádek může být cizí rozpracovaná práce. Lokální historie
  `.qoder/file-history/<session>/<uuid>@vN` umí takovou ztrátu vrátit byte-přesně,
  ale jen pro změny provedené nástrojem Edit/Write. Rozsah členu při mazání
  počítej po znacích a vynechej řetězce: `public static X Y { get; } = new[] {…};`
  je na řádku deklarace sám vyvážený, takže brace-count podle řádků rozsah
  ukončí příliš brzy a nechá osamocené `{…};`. Průkaz, že jsi nesmazal cizí
  řádku, je `git diff --ignore-cr-at-eol --numstat` = `0 N` (bez přepínače
  mate CRLF/LF šum z cizího přepisování).
- `AdvancedCenterService.InvalidateNetworkAnalyzer` a jeho síťová cache (včetně
  rekordu `NetworkAnalyzerStatus`) jsou po vyňatí `GetNetworkAnalyzerAsync` už jen
  prázdný reset; čistě je smažeš až po commitu cizí práce v
  `SystemInsightService.cs` (jedno ze čtyř volání leží tam).
- Source `17.172.0` je vydán a nainstalován (`RELEASE_OK total=120,48 s`,
  `VERSION_BUMP_OK 17.172.0 -> 17.173.0`); push, PR a merge stále čekají na
  výslovný pokyn.
- `dir_walk` je urychlen a lov dalšího čtecího backendu je uzavřen měřením:
  produkční logy ukazují jen externí nástroje (`SLOW file=winget.exe` 184×,
  `powercfg.exe` 6×) a `MAINWINDOW_CTOR` `shellMs=59-77` z `~94` ms je
  konstrukce WinUI vizuálů. Žádná horká managed cesta pro port tedy nezbyla.
- Zbývající známá velká položka je launch + IPC privilegovaného workeru
  (293-416 ms ze 727 ms pasu, ~40 %); to je zásah do bezpečnostního modelu, a
  proto vyžaduje výslovný pokyn. Totéž platí pro živé zásahy (NIC, hardware,
  device).
- Další runtime změnu dělat jen po konkrétním důkazu. Gaming plán, FanAgent ani
  čištěč nebyly v auditu prokázány jako vadné a zůstaly beze změny.

## Neměnit

- Žádné nové diagnostiky v UI, změny živého power plánu, registrů, služeb,
  NIC/DNS/MTU/RSS/TCP, firewallu, driverů, prohlížečů ani RAM cleanupu.
- Čtyři AC `Never` ponechat beze změny.
- CoreTests zůstávají 9 zdrojů/116 testů, QualityTests 43; strict bránu neobcházet.
