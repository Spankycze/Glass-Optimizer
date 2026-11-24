# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 14:55:
  Source `17.111.0`, VerifiedRelease `17.110.0`, Installed `17.110.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 108 je hotová, změřeno, vydaná a nainstalovaná. Obsahový commit
  `2140861`; strict brána `RELEASE_OK total=127,78s`.
- Instalátor `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  SHA `B393A58DBA3486D90812D81D29FAE3382B8D0A66BF4C0D87EE0E836DB63FD34E`,
  49 296 342 B; na desktopu je jediný Compact installer.
- `--silent-install` přes UAC doběhl exit 0. EXE i RuntimeHost `17.110.0.0`,
  HKLM `SpankyhoOptimizer` `17.110.0`, DLL
  `5C259B3F4C65808B312DAFDC2C5F0E2CE61D240D19169FC4003E79FA506286D8`
  / 813 056 B.
- CoreTests 116/116, QualityTests 43/43. Po bumpu Source je nutné držet první
  řádek WORK_PROGRESS na `SpankyVersion`; Quality test ho čte, ne CHANGELOG.
- Větev `publish/17.2.0-production`; record commit `17.110.0` uzavírá tento stav.

## Co dávka 108 udělala

- `native/Spanky.NativeCore/src/fan_curve.rs` přebírá dvě čisté výpočty:
  interpolaci čtyřbodové fan-křivky a AUTO65 regulátor cílové teploty.
  Runtime ABI `0x000D4400`, crate `13.28.0`.
- `FanProfileService` je native-first; původní managed tělo zůstalo funkčním
  fallbackem pro starší jádro. `RustNativeCore` nepoužívá přesnou shodu ABI,
  ale spodní mez a chybějící jednotlivý export nezneplatní celou knihovnu.
- Zachováno `.NET Math.Round` ties-to-even, `NaN` cesta do prvního segmentu,
  ±infinity, unchecked x64 odečítání, clampy 500–2100 a AUTO65 minimum 1620.
  Syrové krajní body vrací `r1`/`r4`, segmenty clampují.
- `devtools/probe-fan-curve-native.ps1`: 65 536 normalizovaných křivek +
  6 080 teplotních/trendových stavů, 0 rozdílů. Stávající
  `RunFanCurveAllocationSmoke`: 4 096/4 096, 16 384 kol, nulové alokace,
  žádné HID zápisy.
- Mikrobenchmark 200 000 volání: 4,347 ms managed vs 6,252 ms native. Port je
  architekturní; žádné zrychlení se netvrdí. Produkce volá jen pár kanálů/tick.
- XAML, `MainWindow*`, vzhled, hardwarové I/O a čtyři AC `Never` se neměnily.

## Další krok

1. Další měřený kandidát: CPU telemetry selection reducer. Nejdřív určit
   skutečné vstupy a call path, pak porovnat obě implementace; nenavrhovat
   zrychlení před měřením.
2. Čtení přes proces bylo uzavřeno dávkou 107. Zbývající nástroje jsou
   fallback, mutace nebo produkt; registry mutace zůstávají managed kvůli
   trvanlivému zápisu. Debloater je poslední.
3. Cyklus: změna → sonda proti `src/.../Native/Spanky.NativeCore.dll` pod
   `pwsh` 7 → CHANGELOG před bránou → scopový commit → `build-release.ps1`
   pod `pwsh` 7 → SHA + `--silent-install` přes UAC → EXE/DLL/HKLM → live gate
   → WORK_PROGRESS heading → 116 + 43 → record commit.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML a veškerý `MainWindow*` code-behind = vzhled. Žádné UI redesign,
  diagnostické panely, nové metriky ani duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTools/CoreTests zůstává na 9 zdrojích a 116 testech (24 v bráně + 92),
  QualityTests 43. Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
- Brána maže `artifacts/`; logovat mimo. `| tail` může skrýt exit kód, rozhoduje
  `RELEASE_OK` v logu a checkpoint. `Start-Process -Verb RunAs` pouštět přes
  `powershell.exe`; bez `-WindowStyle Hidden`, aby token zůstal elevated.
