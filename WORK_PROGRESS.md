## 17.173.0 - release 17.172.0 vydán a nainstalován, 30. 11. 2026

### Živý stav

- Live gate 30. 11. 2026 ve 20:41: Source `17.173.0`, VerifiedRelease
  `17.172.0`, Installed `17.172.0.0`; `SourceHasUnreleasedChanges=true`.
- Ověřený desktop installer má SHA256
  `0273F7C48092D8A8138004CA1FADF7F61DA767CAD4C80F261F23D53AA49B1053`
  (47,82 MB, FileVersion `17.172.0.0`, HKLM `17.172.0`).

### Poslední změna

- **17.172.0 vydán a nainstalován:** strict brána `RELEASE_OK total=120,48 s`
  (end-to-end `145,00 s`), `VERSION_BUMP_OK 17.172.0 -> 17.173.0`, instalátor
  `0273F7C4…B1053`. První pokus selhal na exit `32`: brána zakládala fixtury
  instalátoru v `$env:TEMP`, které přesměrovává `dev-perf-env.ps1`, ale zvýšený
  podprocess je ověřoval proti vlastnímu `GetTempPath()` a fail-closed je zamítl.
  Oprava `3f518cb` přesunula fixtury do reálného uživatelského TEMP; izolace
  instalátoru se neměnila. Instalace přes Compact `--silent-install` proběhla:
  EXE `17.172.0.0`, HKLM `17.172.0`, Program Files DLL `1 053 696 B` se SHA256
  `64F0E42D…903E4` shodnou s `src\SpankyhoOptimizer\Native`.
- **17.172.0 kandidát „analýza PowerShell skriptů" vrácen zpět:** entry point
  `PowerShellCenterService.AnalyzeScriptsAsync` a rekord `ScriptHealthFinding`
  mají nula volajících, ale interní PSScriptAnalyzer engine existuje jen v
  neuložené pracovní kopii (Part02: HEAD 437 vs 878 řádků), šlo o cizí
  rozpracovanou práci. Oba soubory jsou byte-přesně vráceny z lokální historie a
  pět mylných záznamů staženo z `quality-reviewed-api-retirements.txt`.
- **17.172.0 odebraný mrtvý kód:** 1 444 řádků a 61,3 KB v 64 souborech,
  včetně celého `ShellToolkitService.cs` (542 řádků, jediná vazba byla vlastní
  deklarace) a 95 členů v HEAD-čistých souborech (winget toolkit, náhledy
  kurzorů, LianLi efekty, NIC detaily, watchdog smyčka, mrtvé konstanty AI
  politik, `ProcessRunner.StartBackground/StartManaged`, cache counter).
  Skan přes `src`, `tools`, `devtools` a kořenové skripty počítal i řetězce a
  `nameof`; `WindowsActions.ClearTempAsync` mazala celý USER TEMP bez limitu.
  Připsáno 68 záznamů do `quality-reviewed-api-retirements.txt` (236 → 304 řádků,
  CRLF). `RestoreBalancedPowerPlanAsync`, `ClearFileDialogHistory` a
  `RestoreUiBaselineAsync` zůstávají: jsou to plánované cesty návratu.
- **17.172.0 urychlení `dir_walk`:** rekurzivní průchod, který počítá agregovaný
  rozměr adresáře (`spanky_get_directory_usage_utf8`, stávající export, žádné
  nové ABI), nyní expanduje frontu adresářů až `WALK_WORKERS = 4` čtenáři přes
  `std::thread::scope` a `Queue` s `Mutex`/`Condvar`. Malá fronta se stále
  zpracovává jednovláknově, mělký strom tedy za nitky neplatí. Sčítání je
  per-thread a součet nezávisí na pořadí návštěvy; strom, v němž čtenář spadne
  nebo byl zrušen, vrací `None` a volající drží vlastní výsledek, nikdy
  nedojde k podhlášení. Skok na `FindExInfoBasic` +
  `FIND_FIRST_EX_LARGE_FETCH` byl implementován a změřen, ale dal jen
  0,94–1,41× (na C: je `NtfsDisable8dot3NameCreation = 0x1`), proto byl
  vrácen. Crate `13.89.0`, UI a veřejné API se nemění.
- **17.172.0 TEMP sweep:** průchod USER TEMP (`SafeTempCleanupService.Scan`) je
  native-first přes nové Rust ABI `0x000D7E00` a export
  `spanky_sweep_temp_files_utf8` (`temp_sweep.rs`, crate `13.88.0`). Jedna
  enumerace `FindFirstFileExW` nese atributy i délku, takže odpadá dvojí
  zjišťování metadat na soubor; again-check před smazem a potvrzení absence po
  smazání zůstaly. Export vrací jen počítadla, žádné cesty přes FFI a nemá
  sizing mód, protože `delete` je mutace. Managed průchod zůstává fallback.
  `dir_walk.rs` přidává `entry_units` (porovnání jména bez NUL paddingu).
- Volitelné Windows funkce mají native-first DISM API fallback v Rustu
  (`dism_features.rs`, crate `13.87.0`); CIM zůstává primární.
- `DnsBenchmarkService.QueryUdpAsync` je native-first přes ABI `0x000D7D00`
  a `spanky_try_dns_udp_query` (`std::net::UdpSocket`, IPv4 i IPv6,
  `ArrayPool<byte>` a span parser); managed `UdpClient` fallback zůstává.
  Ve stejném Source jsou ICMP latence (`0x000D7C00`) a interrupt inventůra
  (`0x000D7500`).
- Vývojové a sestavovací cesty směrují na C: přes
  `%LOCALAPPDATA%\SpankyDevCache`; i přímý `build-dev.ps1` načítá
  `dev-perf-env.ps1`. Balíčky NuGetu a výstupní cesty projektu se nemění.

### Ověření

- Živý USER TEMP (30 001 položek, `truncated=True`), střídané MANAGED/NATIVE
  průchody ve stejném procesu: `2 713 / 2 667 / 2 459 / 2 382 ms` proti
  `28,2 / 26,4 / 24,1 / 24,7 ms` = **96,2×** medián; počítadla se shodla `7/8`
  průchodů a odchylka o 1 soubor nastala i MANAGED proti MANAGED, tedy tok
  stromu přes 24 h hranici, ne chyba konverze.
- Cílená sonda `devtools/probe-temp-sweep-native.ps1` (453 položek, fixture s readonly,
  system, hidden, GPUCache/ShaderCache, junction a 120/60 znaků hlubokou cestou):
  `PROBE_PARITY_OK` s 0 DIFF — preview `438 423 0 6 0 48817 0 0`
  (`30,4 ms` managed vs `4,9 ms` native = 6,2×), clean
  `438 423 423 6 0 48817 48817 0` (`80,7 ms` vs `52,7 ms` = 1,53×), ochranné
  adresáře a junction zůstaly, opakovaný native clean `15 0 0 6 0 0 0 0`.
- Sonda odhalila skutečnou chybu první verze: `cache_directory_is_protected`
  dostávalo 260 unitů find bufferu včetně NUL paddingu, `GPUCache` tedy
  neodpovídalo tabulce a native do něj vstoupil. Opraveno `entry_units`.
- `cargo test --release` `175/175`, `cargo clippy --all-targets` bez varování,
  `cargo fmt --check` čistý. Kanonická DLL `src\SpankyhoOptimizer\Native` je
  `1 053 696 B` (crate `13.89.0`), SHA256
  `64F0E42DB869B4D2AAB34417C762B7AEB0FD9EC999EB7002C577FBEA99E903E4`; při stejném
  rozměru má po přestavěním jiné hash – nativní build není byte-reprodukovatelný.
  Blob `dir_walk.rs` je CRLF, proto se po úpravě vrací na CRLF (diff 219/68 ne 304/153).
- A/B `dir_walk` proti DLL před urychlením (finální běh, střídané průchody ve
  stejném procesu, pět stromů): živý `%TEMP%` `85,9 → 27,2 ms` = `3,16×`,
  registr LocalAppData `941,9 → 325,5 ms` = `2,89×` (92 672 souborů /
  17 538 adresářů), `pnpm` store `40,7 → 15,7 ms` = `2,59×` (1 351 souborů /
  759 adresářů), NuGet `1,01×` a Explorer `0,98×` (tři resp. nula adresářů,
  tam se vícefázový chod nekoná). Všechny řádky
  (`files/bytes/dirs/reparse/errs/depth`) jsou shodné a každá DLL je vrací
  stabilně (`DIRWALK_PARITY_OK trees=5`); dříve naměřený rozdíl o jeden
  soubor v živém TEMP byl pohyb souborů mezi pasy, ne chyba průchodu. TEMP
  sonda po přestavění proti finální DLL stále tiskne `PROBE_PARITY_OK`.
- Delete cesta (`delete=true`) byla ověřena na fixture, na živém TEMP se záměrně
  nespouštěla, aby nedošlo k zásahu do uživatelských souborů bez výzvy.
- Build a test po obnovení analýzy skriptů: Release build appky `0` chyb
  (35 upozornění, z toho 5 NU1510 z Core), CoreTests `116/116`, QualityTests
  `43/43`; diff obnovených souborů oproti HEAD je zpět `460/19` a `215/34`, EOL
  zůstal LF a diakritika se zachovala.
- Build a test po kolech mrtvého kódu: Release build `0` chyb (40 upozornění),
  CoreTests `116/116`, QualityTests `43/43` (po zkrácení handoffů opakováno
  `43/43`, 0 selhání). Diff všech 64 dotčených souborů je
  po `git diff --ignore-cr-at-eol` čistě deleční (`0 N`), tedy žádná cizí řádka
  nepřišla o život; bez toho přepínače numstat ukazuje celopígový šum, protože
  jiné sezení přepisuje některé soubory z LF na CRLF. Snapshot z lokální historie se od pre-edit
  stavu lišil právě o mých 291 + 1 řádků a o nic navíc, tedy obnova je
  byte-přesná. `--powershell-status-cache-smoke`
  (elevovaně) tiskne `POWERSHELL_STATUS_CACHE_SMOKE_OK requests=5
  processStarts=1 boundedHistory=true`. Produkční
  logy neobsahují žádný další horký managed čtecí backend: `SLOW` hlášky jsou
  jen externí nástroje (`winget.exe` 184×, `powercfg.exe` 6×) a rozpad
  `MAINWINDOW_CTOR` dává `shellMs=59-77` z celkových `~94` ms, což je konstrukce
  WinUI vizuálů, ne I/O.
- Feature snapshot na CIM-primary: parity `3/3`, medián `597,36 ms` proti
  baseline `593,13 ms`, DISM fallback `756,25 ms` proti procesovému
  `1 850,37 ms`. UDP parity `7/7` a C# wrapper `4/4`;
  `--dns-benchmark-smoke` exit `0` (`total=24 alive=15 avgMs=3,6`).
- Tepelný no-op build: V: `398,3 ms` proti C: `321,6 ms` (`19,3 %` méně);
  `build-fast.ps1` Debug `17.172.0` za `1,81 s`. Startup smoke `218/229 ms`
  první pas, `207/216 ms` zahřátý, baseline `195/217 ms` – runtime zlepšení
  není prokázáno. Cílený whitespace check s CRLF pravidlem bez nálezu.
- UI ani nastavení Windows se neměnily.

### Otevřeno

- Source `17.172.0` zůstává nevydaný. Commit, push, PR, merge, release ani instalace
  nejsou automaticky povoleny.
- Odebrání analýzy PowerShell skriptů je odloženo: entry point je mrtvý, ale
  interní engine drží neuložená cizí práce. Udělej ho až po jejím commitu nebo na
  výslovný pokyn a do `quality-reviewed-api-retirements.txt` pak dej jen
  `AnalyzeScriptsAsync` a `ScriptHealthFinding`.
- Ve stejné pracovní kopii průběžně commituje jiné sezení (nejnovější `134a462
  Remove verified dead C# and RuntimeHost code`, 67 špinavých souborů). Před
  dalším mazáním „mrtvého" kódu proto u každého souboru zvlášť porovnej
  `git show HEAD:<path>` s pracovní kopií – hrozí, že kandidát je jen neuložený
  přidavek cizí práce.
- Rozsah členu při mazání počítej po znacích a vynechej řetězce: u
  `public static X Y { get; } = new[] { … };` je řádek deklarace sám o sobě
  vyvážený, takže brace-count podle řádků ukončí rozsah už tam a nechá
  osamocené `{ … };` (154 chyb CS1519/CS1022 v `CursorThemeService.cs`; po
  opravě obnoveno ze snapshotu a převedeno znovu).
- `AdvancedCenterService.InvalidateNetworkAnalyzer` a jeho síťová cache
  (`_networkCache`, `_networkCacheAt`, `_networkInFlight`, `NetworkGate`,
  `_networkGeneration`, rekord `NetworkAnalyzerStatus`) jsou po vyňatí
  `GetNetworkAnalyzerAsync` už jen prázdný reset – smazat se nedá čistě,
  protože jedno ze čtyř volání leží v `SystemInsightService.cs` s cizími
  insertions. Udělej po commitu této cizí práce.
- Další runtime změna vyžaduje nový konkrétní důkaz; Gaming plán, FanAgent ani
  čištěč neměly v auditu prokázanou závadu a nebyly měněny.
- Lov dalšího čtecího backendu pro Rust je uzavřen měřením: produkční logy
  neukazují žádnou horkou managed cestu (externí nástroje a WinUI konstrukce
  shellu), `dir_walk` je nejdražší průchod a ten je nativní a parallélní.
  Zbývající známá velká položka je launch + IPC privilegovaného workeru
  (293-416 ms z 727 ms pasu), což je zásah do bezpečnostního modelu a vyžaduje
  výslovný pokyn.
