## 17.68.0 - 22. 11. 2026, Dávka 61 vydána a nasazena jako 17.67.0
- Vydání 17.67.0: brána RELEASE_OK 127,17 s, kompakt 46,93 MB SHA
  `999F298F7F861A7FB088D2AB14E5CDF7508AD78C68F69ED3D720C34E7796CAB6` ověřený u
  artifactu i desktop kopie, nasazeno `--silent-install` přes UAC. Po instalaci
  EXE 17.67.0.0, HKLM DisplayVersion 17.67.0,
  `Spanky.NativeCore.dll` zůstává `01CB60C5DEC703068FF11EA57DC1ABDB8EC67C576E46479234C9810CA7860126`.
- Dávka 61: studený detail inventáře stál na tom, že `ResolveLogo` četl
  `InstalledLocation` a `Logo` pro každý balíček zvlášť. Nové `PlanLogos`
  prochází paměťovou i trvalou mapu sériově, missy resolvuje šesti čtečkami a
  výsledky vrací do map a počítadel opět sériově. A/B ve stejném buildu
  (konstanta `MetadataReaders` 6 proti 1): studený detail 840 na 293 ms (2,87x),
  teplý 268 na 145 ms, shrnutí 165–173 na 41–46 ms. Počítadla i výstup shodné
  (`count=81`, `logoCache=81`, 81 missů pak 81 zásahů, `logos=73`). Sonda
  ukázala WinRT jako původce: 81 balíčků sériově 274 ms, šest čteček 61 ms,
  osm 43 ms, hash vyřešených cest ve všech variantách stejný.
- Dávka 60, vydáno jako 17.66.0: `ReadMetadata` čte `DisplayName` a
  `PublisherDisplayName` šesti čtečkami do indexovaného pole (3,4–3,8x shrnutí,
  1,78x detail), sdílené mapy a deduplikace `GroupBy(...).First()` zůstávají
  sériové a v pořadí enumerace. Tentýž sken volá i worker `apps`, selhání
  jednoho balíčku už nezahodí celý sken. RCW `Package` je agile (113 čtení z
  poolových vláken, 0 selhání). Zamítnuto `FindPackage()` ve zpětné kontrole
  odebrání: čte se jen `Id.FullName` (3,1 ms pro 81 balíčků), výměna by změnila
  semantiku ověření pro všechny uživatele.
- Dávka 55–59, vydáno jako 17.65.0: jediné durabilní psaní záloh místo šesti
  (12,66 na 1,55 ms, dvanáct míst), předaný výčet jmen hodnot ve strážní
  kontrole (1,97x), zamítnuté bodové čtení inspektorů GTweak (0,90x) a spodní
  mez mutací (6,7 mikrosekundy proti 1 550 za psaní souboru).
- Vydání 17.66.0: brána RELEASE_OK 132,50 s, kompakt 46,93 MB SHA
  `08FDBC2EFF634734E4D65DE8CF7D9D98533F847411A01083E29806BF5A126B18` ověřený u
  artifactu i desktop kopie, po instalaci EXE 17.66.0.0 a HKLM 17.66.0.
  Ověření tohoto cyklu: Release build bez chyb, CoreTests 116/116, QualityTests
  43/43, `--debloat-cache-smoke` SMOKE_EXIT=0. Rust core se nemění,
  `Spanky.NativeCore.dll` zůstává `01CB60C5DEC703068FF11EA57DC1ABDB8EC67C576E46479234C9810CA7860126`.
- Vydání 17.65.0: striktní brána RELEASE_OK 134,62 s, instalátor
  `C6949AD21C5EEAB608B76DE19D3B86156E4B8B06D1902D18C8B86B2F2B07DF20`
  (46,93 MB), nasazeno `--silent-install` přes UAC. Live gate ukazuje
  Installed 17.65.0.0, HKLM DisplayVersion 17.65.0, Source 17.66.0;
  `Spanky.NativeCore.dll` zůstává `01CB60C5DEC703068FF11EA57DC1ABDB8EC67C576E46479234C9810CA7860126`.
- Brána 17.64.0: CoreTests 116/116, QualityTests 43/43, RELEASE_OK
  total=133,05 s, kompakt 46,92 MB SHA
  `2EB23C97F92092D55742D043D85123D4BCAB2854D54DE2DE84DE46217B86904B`; po
  instalaci `EXE_FILE=17.64.0.0`, `HKLM=17.64.0`. Nezávažné `MSB3030`
  (`runtime-host-publish`, `selfContainedBuilt=false`) hlásit.

## 17.64.0 - Dávka 48-54
- 49: `spanky_get_named_process_aggregate_utf8` volal sám sebe s nulovým
  bufferem jen kvůli velikosti; teď kreslí rovnou a drží grow-only hint:
  72,69 na 37,62 ms (1,93x), otisk `208698F5CA29`. Crate 13.8.0, ABI
  `0x000D2D00` beze změny.
- 54: režim 6 snapshotu má stejnou podobu záznamu jako režim 3, ale bez
  system-wide projití vláken, které stojí ~26,7 ms. Využívá ho
  `TryGetProcessCpuSnapshot(includeThreadCounts: false)` jen v
  `AiSystemPerformancePolicy`: 44,14 na 11,88 ms (3,72x), 264/264 řádků,
  `nameDiff=0 statusDiff=0`. `AdaptivePowerRuntimeService.Tick` zůstává na 3.
- 50-52: tečka a dva tečky se oddělují bez skládání jména (11 527 alokací na
  průchod, 1,04x = pod prahem), buffer PDH GPU se vrací mezi vzorky, filtr
  názvu řadiče porovnává UTF-16 přímo. `cargo clippy --release` bez hlášení.
- 53: oprava dvojmo zakódované češtiny v hlášce `WriteServiceStartType`.
- 48: nastavení napájení otevírá a ověřuje listy relativně z drženého rodiče,
  26 dvojic 1,87 na 0,92 ms (2,03x), 189/189 verdiktů existence shodných.

## 17.62.0 - 47, 17.61.0 - 46, 17.60.0 - 45, 17.59.0 - 44
- 47: zásada Obchodu přes bodové čtení (čtyři až pět volání na dvě);
  46: `FxProperties` zvuku z držené kořene a jediná enumerace jmen při obnově.
- 45: `Device Parameters` USB relativně z otevřeného rodiče (103 listů,
  1,35-1,55x); 44: korekce 43 - A/B se měří proti kódu, který aplikace volá.

## 17.57.0 - 42, 17.55.0 - 40, 17.53.0 - 38, 17.50.0 - 35
- 42: bodové čtení do tří míst `RegistryBackupStore` plus TweakFactory,
  AdvancedCenter, StartupDelay a sonda zvuku (17 700 čtení 262 proti
  1 431 ms = 5,5x) a oprava dekodéru DWORD/QWORD na nepodepsaná čísla.
- 40: `spanky_set_task_enabled_checked` (3 proti 13 ms); 38: davka XML
  dispatch přes typované COM; 35: `IRegisteredTask::SetEnabled`.
