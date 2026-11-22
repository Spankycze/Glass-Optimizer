## 17.70.0 - 22. 11. 2026, Dávka 63 vydána a nasazena jako 17.69.0
- Vydání 17.69.0: brána RELEASE_OK 136,64 s (end-to-end 162,97 s), kompakt
  46,94 MB SHA `4868F1859B720E83E63BDF798FA8B5887C8E878DDA2473E682F157A473BF19DA`
  shodný u artifactu, desktop kopie i po `--silent-install` přes UAC
  (návratový kód 0). EXE 17.69.0.0, `Spanky.NativeCore.dll` zůstává
  `01CB60C5DEC703068FF11EA57DC1ABDB8EC67C576E46479234C9810CA7860126`,
  CoreTests 116/116 před commitem.
- Dávka 63 (transport workeru): `WorkerClientService.Escape` unikalo jen
  uvozovky. Parser argumentů slučuje běh zpětných látek těsně před uvozovkou,
  takže JSON payload s hodnotou končící oddělovačem cesty dorazil do workeru
  zkrácený a jako neplatný JSON. Nové quoteování zdvojnásobí běhu před
  uvozovkou i na konci argumentu: stará cesta převezme 3 z 8 vzorků, nová
  všech 8 přesně podle round-tripu reálným .NET procesem.
  200 tisíc volání 23,2 na 21,0 ms.
  Transportní smoke (output path, cleanup, stream) a CoreTests 116/116 prošly.
- Zamítnuto měřením: raný `--worker` dispatch v `Program.Main` před
  `Application.Start` dal 464 proti 481 ms (minimum ze 5 běhu týhože buildu),
  protože obsluha končí před oknem v obou cestách; `Main` se dosáhne za 64 ms.
- Zamítnuto měřením: `Process.GetProcesses()` za vydaným native snapshotem -
  7,0 ms řídicí smyčka launcheru a 9,1 ms dvě `GetProcessesByName` proti
  5,4 ms snapshotu je pod prahem jednoho kliknutí a `PriorityClass` potřebuje
  objekt `Process`, ne textovou inventuru.
- Dávka 62: `UserScopedCacheService.PathFor` skládal cestu od nuly -
  `GetInvalidFileNameChars()` vrací pokaždé nové pole a 42 `Replace` proběhlo
  i pro čistá ASCII jména klíčů; adresář cache pokaždé z `GetFolderPath`.
  Oboje je teď statické a nahrazovací smyčka běží až po jediném `IndexOfAny`
  skenu: 0,880 na 0,135 mikrosekundy (6,51x) na 38 volacích místech, výstup
  pro čisté i poškozené klíče shodný.
- Zamítnuto měřením: `[GeneratedRegex]` proti compiled instanci 0,94x
  (68,1 proti 23,1 ms), statické `JsonSerializerOptions` 0,99-1,10x,
  source-gen deserializace 0,96-1,27x, memoizace `LianLiSlInfinityService
  .Detect()` 0,29-0,31 ms na celou HID enumeraci, streamové čtení cache
  1,79x na 14 KB ale 0,97x na 41 KB (vráceno). Memoizace `winget --version`
  (88-176 ms za spawn) kryje jen studenou cestu za 7,9 s, tedy 1,5-2 %, a
  trvalá cesta spawn už teď vůbec nedělá.
- Blokátor dalších dávek: worker protokol (`WorkerHostService.cs`,
  `WorkerMutationService.cs`, `WorkerPayloads.cs`, `WorkerPrivilegePolicy.cs`)
  je cizí dirty a nesahatelný; read strana je vyčerpaná, zbývající nástrojová
  volání v čistých souborech jsou mutace (`fsutil`, `netsh`, `pnputil
  /restart-device`), které bez živého zásahu neověřím. Cizí dirty sada pod
  `src` a `native` má aktuálně 242 souborů, `native/Spanky.NativeCore` sám
  čistý je.
- Dávka 61: `PlanLogos` resolvuje logo šesti čtečkami jen pro missy, mapy a
  počítadla zůstávají sériové. A/B přepnutím `MetadataReaders` 6 proti 1 ve
  stejném buildu: studený detail 840 na 293 ms (2,87x), teplý 268 na 145 ms,
  shrnutí 165-173 na 41-46 ms, výstup shodný (`count=81`, `logos=73`).
- Dávka 60, vydáno jako 17.66.0: `ReadMetadata` čte `DisplayName` a
  `PublisherDisplayName` šesti čtečkami do indexovaného pole (3,4-3,8x shrnutí,
  1,78x detail); sdílené mapy a deduplikace zůstávají sériové. RCW `Package` je
  agile (113 čtení z poolových vláken, 0 selhání). Zamítnuto `FindPackage()` ve
  zpětné kontrole odebrání: čte se jen `Id.FullName`, výměna by změnila
  semantiku ověření.
- Dávka 55–59, vydáno jako 17.65.0: jediné durabilní psaní záloh místo šesti
  (12,66 na 1,55 ms, dvanáct míst), předaný výčet jmen hodnot ve strážní
  kontrole (1,97x), zamítnuté bodové čtení inspektorů GTweak (0,90x) a spodní
  mez mutací (6,7 mikrosekundy proti 1 550 za psaní souboru).
- Starší vydání 17.64.0-17.67.0: brány 127,17-134,62 s, každé COMPACT i HKLM
  ověřené, CoreTests 116/116 a QualityTests 43/43; detail jen v `CHANGELOG.md`.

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
