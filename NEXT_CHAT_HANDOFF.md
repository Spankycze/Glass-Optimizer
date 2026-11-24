# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 19:11:
  Source `17.117.0`, VerifiedRelease `17.116.0`, Installed `17.116.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 114 je vydaná a nainstalovaná. Obsahový commit `3f0fd4b`;
  strict brána `RELEASE_OK total=175,52s`.
- Instalátor `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  SHA `C87A06FCE89AF89D6C26A48E60F7ACDC7943E32B2B16C76265F1B148C2C9B9B1`;
  na desktopu je jediný Compact installer.
- `--silent-install` přes UAC doběhl exit 0. EXE i RuntimeHost `17.116.0.0`,
  HKLM `SpankyhoOptimizer` `17.116.0`, DLL
  `8E1D219644BBD949ACDB96F815CB253E3DAE9ADE0C2AD695D677D99CF93B6E4E`
  / 840 704 B; zdroj i instalace mají stejný hash.
- CoreTests 116/116, QualityTests 43/43. První řádek WORK_PROGRESS je po bumpu
  nastavený na `17.117.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 114 udělala

- `activity_process_ranking.rs` přenesla finální stabilní top-30 výběr procesů
  do Rustu. ABI `0x000D4A00`, crate `13.34.0`, kandidát 16 B (`Mb`/`Id`), výstup
  jsou indexy; jména a working-set čtení zůstávají ve stávajících vrstvách.
- Produkce je native-first bez mezi pole `ActivityProcessEntry`; původní
  `TopCollector` zůstává funkčním fallbackem. XAML a `MainWindow*` se neměnily.
- Parita zachovává maximum 30, sestupné MB, stabilní tie-breaker podle indexu,
  ignorování `Id == 0` beze ztráty indexu, signed 64bitové vstupy i zaokrouhlení MB.
- Probe nad zdrojovou i nainstalovanou DLL: 4 096 scénářů, 513 305 řádků,
  0 rozdílů; 6 boundary, 8 raw guards, 2 fallbacky a deterministický cache smoke.
- Produkční 30řádkový `Capture`: 89,703 ms managed vs 32,520 ms native (2,76×),
  alokace 37 600 040 vs 27 840 040 B (26 % méně).

## Další krok

1. Vytvořit record commit dávky 114 a uložit project auto-memory.
2. Vybrat další čisté managed jádro bez I/O a bez nového UI. Kandidátem je
   specializovaný `BoundedLruCache`, ale ještě nebyl zvolen. Nejprve inventura
   a parity contract; textová pravidla nad drženými stringy neportovat pro čas.
3. Cyklus: změna → sonda nad `src/.../Native/Spanky.NativeCore.dll` pod
   `pwsh` 7 → CHANGELOG před bránou → scopový commit → `build-release.ps1`
   pod `pwsh` 7 → SHA + `--silent-install` přes UAC → EXE/DLL/HKLM → live gate
   → WORK_PROGRESS heading → 116 + 43 → record commit. Debloater zůstává poslední.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML a veškerý `MainWindow*` code-behind = vzhled. Žádné UI redesign,
  diagnostické panely, nové metriky ani duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech (24 v bráně + 92 cíleně),
  QualityTests 43. Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
- Brána maže `artifacts/`; logovat mimo. `| tail` může skrýt exit kód, rozhoduje
  `RELEASE_OK` v logu a checkpoint. `Start-Process -Verb RunAs` pouštět přes
  `powershell.exe`; bez `-WindowStyle Hidden`, aby token zůstal elevated.
