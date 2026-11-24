# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 18:16:
  Source `17.115.0`, VerifiedRelease `17.114.0`, Installed `17.114.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 112 je vydaná a nainstalovaná. Obsahový commit `1f94f1c`;
  strict brána `RELEASE_OK total=124,72s`.
- Instalátor `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  SHA `18D67FCDC65ECFACA54CA2836BC196F4A5FFF71E55A2E6E7E1C7648EA12DCBB4`;
  na desktopu je jediný Compact installer.
- `--silent-install` přes UAC doběhl exit 0. EXE i RuntimeHost
  `17.114.0+1f94f1c0924409b17048e8ef8c69987c9eb16cfb`,
  HKLM `SpankyhoOptimizer` `17.114.0`, DLL
  `B6F67944DB7149BAD0F47ACCC8E40BECBE44982EEC35B9C8EE861FC2E5712C2B`
  / 831 488 B; zdroj i instalace mají stejný hash.
- CoreTests 116/116, QualityTests 43/43. První řádek WORK_PROGRESS je po bumpu
  nastavený na `17.115.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 112 udělala

- `native/Spanky.NativeCore/src/ai_workload_forecast.rs` drží 168 hodinových
  bucketů, EMA a statistiky aktivity. ABI `0x000D4800`, crate `13.32.0`.
- Zachovány první vzorek, `Alpha = 0.05`, minimálně 30 vzorků, práh 0,70,
  standard error a saturace `int.MaxValue`; perzistence JSON zůstala beze změny.
- `AiWorkloadForecastService` je native-first; managed tělo zůstalo funkčním
  fallbackem. Runtime selhání nejprve převede snapshot a až potom přepne model.
- Probe nad skutečnou službou i FFI: 4 096 scénářů, 330 108 addů i dotazů,
  0 rozdílů; osm chybných modelů, invalid native inputs, oba smokes, byte shoda
  persisted JSON.
- Benchmark 5 076 ms managed vs 6 907 ms native; obě cesty 0 B v měřeném cyklu.
  Port je architekturní, žádné zrychlení se netvrdí.
- XAML, `MainWindow*`, vzhled, hardwarové I/O a čtyři AC `Never` se neměnily.

## Další krok

1. Přenést čistý `AdaptiveProcessSampleMetricWindow` za samostatnou ABI;
   charakterizovat sumy, invalid vstupy, snapshot a `TakeAndReset`. DNS a
   bufferbloat zůstávají kvůli síťové orchestráci mimo tenhle cyklus.
2. Cyklus: změna → sonda nad `src/.../Native/Spanky.NativeCore.dll` pod
   `pwsh` 7 → CHANGELOG před bránou → scopový commit → `build-release.ps1`
   pod `pwsh` 7 → SHA + `--silent-install` přes UAC → EXE/DLL/HKLM → live gate
   → WORK_PROGRESS heading → 116 + 43 → record commit.
3. Debloater zůstává poslední.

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
