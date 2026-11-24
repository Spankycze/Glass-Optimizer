# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 18:42:
  Source `17.116.0`, VerifiedRelease `17.115.0`, Installed `17.115.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 113 je vydaná a nainstalovaná. Obsahový commit `b1d9e30`;
  strict brána `RELEASE_OK total=110,52s`.
- Instalátor `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  SHA `2D9884EB57D54EC495D89E5C25C6B6471BCDCD63D15A27A017DE9174C46940C4`;
  na desktopu je jediný Compact installer.
- `--silent-install` přes UAC doběhl exit 0. EXE i RuntimeHost
  `17.115.0+b1d9e30b634336afcc70dc41c59a2c448c5d7357`, HKLM
  `SpankyhoOptimizer` `17.115.0`, DLL
  `200994055D6024C739E1ACDC7B6EEFC36C17EA6550F7D9A693E5F781CB0047AF`
  / 833 536 B; zdroj i instalace mají stejný hash.
- CoreTests 116/116, QualityTests 43/43. První řádek WORK_PROGRESS je po bumpu
  nastavený na `17.116.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 113 udělala

- `adaptive_process_sample_metric_window.rs` drží kompletné minutové agregace
  procesního monitoringu. ABI `0x000D4900`, crate `13.33.0`, snapshot 152 B.
- Zachovány první vzorek, invalid vstupy bez změny stavu, unchecked sumy, IEEE
  aritmetika, signed-zero `Math.Min`/`Math.Max` a reset po `TakeAndReset`.
- `AdaptiveProcessSampleMetricWindow` je native-first s funkčním managed
  fallbackem. Selhání handleu resetuje okno; aktuální add se znovu zpracuje
  managed cestou. Zavřený SafeHandle nepropadne nechycenou výjimkou.
- Probe nad skutečnou službou i FFI: 4 096 scénářů, 293 020 addů, 55 425 čtení,
  0 rozdílů; 19 invalid vstupů, 90 hraničních kombinací, 4 null guards, 3 fallbacky.
  Probe nad nainstalovanou DLL také prošla s ABI `0x000D4900`.
- Benchmark 2,682 ms managed vs 6,274 ms native; obě cesty 0 B. Port je
  architekturní, native FFI je přibližně 2,34× pomalejší; žádné zrychlení se netvrdí.
- XAML, `MainWindow*`, vzhled, hardwarové I/O a čtyři AC `Never` se neměnily.

## Další krok

1. Vytvořit record commit dávky 113 a uložit project auto-memory.
2. Vybrat další čisté managed jádro bez I/O a bez nového UI. Nejprve inventura
   a parity contract; záměrně neportovat textová pravidla nad stringy, které už
   volající drží v paměti. Debloater zůstává poslední.
3. Cyklus: změna → sonda nad `src/.../Native/Spanky.NativeCore.dll` pod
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
- CoreTests zůstává na 9 zdrojích a 116 testech (24 v bráně + 92 cíleně),
  QualityTests 43. Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
- Brána maže `artifacts/`; logovat mimo. `| tail` může skrýt exit kód, rozhoduje
  `RELEASE_OK` v logu a checkpoint. `Start-Process -Verb RunAs` pouštět přes
  `powershell.exe`; bez `-WindowStyle Hidden`, aby token zůstal elevated.
