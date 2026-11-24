# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 17:43:
  Source `17.114.0`, VerifiedRelease `17.113.0`, Installed `17.113.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 111 je vydaná a nainstalovaná. Obsahový commit `fa16ce5`;
  strict brána `RELEASE_OK total=130,25s`.
- Instalátor `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  SHA `9B0A3D12A7C582807189D820B3A77CB3E8EC258AEEA0DFECDDB8D5C27367E77A`;
  na desktopu je jediný Compact installer.
- `--silent-install` přes UAC doběhl exit 0. EXE i RuntimeHost `17.113.0.0`,
  HKLM `SpankyhoOptimizer` `17.113.0`, DLL
  `B1F9BCB239FF05F770278416AFC3B76215ABA13EE084D9712511E355B6DA751D`
  / 829 440 B; zdroj i instalace mají stejný hash.
- CoreTests 116/116, QualityTests 43/43. První řádek WORK_PROGRESS je po bumpu
  nastavený na `17.114.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 111 udělala

- `native/Spanky.NativeCore/src/gpu_telemetry.rs` přebírá výběr teploty a zátěže
  GPU. ABI `0x000D4700`, crate `13.31.0`; snapshot 56 B.
- Priorita teploty `GPU Core` → `Hot Spot` → maximum; zátěž
  `GPU Core`/`Core`/`D3D 3D` → maximum. První vítěz, fallback jména GPU,
  rozsahy, embedded NUL, surrogáty a `Math.Round` ties-to-even zůstaly.
- `GpuTelemetrySelectionReducer` je native-first; managed tělo zůstalo funkčním
  fallbackem. Selhání native sample vyhodí výjimku, aby nevznikl částečný mix.
- Probe: 4 096 scénářů, 131 072 addů, 0 rozdílů; reálný pas 24 senzorů
  RTX 3060 Ti.
- Benchmark 2 326 ms managed vs 4 972 ms native; alokace 345 664 vs 528 064 B.
  Port je architekturní, žádné zrychlení se netvrdí.
- XAML, `MainWindow*`, vzhled, hardwarové I/O a čtyři AC `Never` se neměnily.

## Další krok

1. Vybrat dalšího čistého kandidáta z aktuálního managed povrchu; nejdřív
   charakterizovat skutečné vstupy a call path, ne předpokládat zisk.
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
