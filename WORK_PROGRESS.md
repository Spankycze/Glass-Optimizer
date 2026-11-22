## 17.66.0 - 22. 11. 2026, Dávka 55-59 vydána a nasazena jako 17.65.0
- Dávka 55: strážní kontroly vlastníka ve výměnách `ExeWarnings`, `ExplorerHome`
  a `OneDriveNav` už vyčísly jména hodnot pro test prázdnoty klíče, ale na
  hodnotu si sahaly podruhé přes `GetValueNames()`. Vyčíslení se předává dál:
  pět klíčů 2 430 mikrosekund na 1 231 (1,97x), tedy 80 mikrosekund na čtení a
  125 až 154 na klíčích se 49 a 77 hodnotami.
- Dávka 58: každá uložená původní hodnota přepsala celý 34kilobytový soubor
  záloh s durabilní bariérou. Šest hodnot stálo 12,66 ms proti 1,55 ms pro
  jediné psaní, obsah souboru se nemění. Spojeno na 12 místech: SettingSync,
  LocationExtras, MultiString, OneDriveNav, PointerPrecision, RealtekIdle,
  RotatingLockScreen, SystemInterface dvakrát, MoreSystemInterface, TipsToast a
  ExeWarnings. `SaveOriginalAsync` teď deleguje na `SaveOriginalsAsync`, takže
  existuje jediná implementace; při selhání uprostřed se dosud uložené hodnoty
  zapíšou dřív, než se vyhodí výjimka, takže rollback nepřijde o nic, co už
  bylo pořízeno.
- Dávka 56 a 57: změřeno a zamítnuto. Bodové nativní čtení v inspektorech
  GTweak dalo 0,90x (602,7 ms managed proti 669,2 ms native); druhý výčet jmen
  v audio a zálohových cestách je záměrný read-back po zápisu nebo čte jiný
  klíč; 190 ms sidebaru (medián ze 171 startů) tvoří samotné vytváření
  ovládacích prvků WinUI, protože ikony i štětce už jsou ve sdílené cache.
- Dávka 59: spodní mez mutací. Idempotentní zápis stejné hodnoty stojí
  6,7 mikrosekundy, čtení 6,8 a otevření klíče 10,8, kdežto jedno durabilní
  psaní souboru 1 550. Registrační zápisy proto zůstávají managed - port do
  Rustu by z celého průchodu upustil 0,1 ms. Inventura spawnů: 4krát powercfg
  (text guardu), 1krát pnputil, netsh a bcdedit, všechna jsou skriptová nebo
  zakázaná, žádný živý proces se nedá nahradit.
- Ověření: DEV_BUILD_OK 18,59 s, CoreTests 116/116 za 318 ms, QualityTests
  43/43 za 4 s. Rust core se neměnil, `Spanky.NativeCore.dll` zůstává
  `01CB60C5DEC703068FF11EA57DC1ABDB8EC67C576E46479234C9810CA7860126`.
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
