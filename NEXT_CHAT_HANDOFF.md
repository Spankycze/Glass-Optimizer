# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 16:06:
  Source `17.112.0`, VerifiedRelease `17.111.0`, Installed `17.111.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 109 je vydaná a nainstalovaná. Obsahový commit `c547c83`;
  strict brána `RELEASE_OK total=130,43s`.
- Instalátor `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  SHA `966495593DE77D4AD6181D16D17030732DA4490104F8FD190016F27BA8018CD6`,
  49 304 534 B; na desktopu je jediný Compact installer.
- `--silent-install` přes UAC doběhl exit 0. EXE i RuntimeHost `17.111.0.0`,
  HKLM `SpankyhoOptimizer` `17.111.0`, DLL
  `C100D7B85CBA9A1AA1779B3557662CB8F3BC038D56D2AC6D74056135A5FDE24D`
  / 822 784 B; zdroj i instalace mají stejný hash.
- CoreTests 116/116, QualityTests 43/43. První řádek WORK_PROGRESS je po bumpu
  nastavený na `17.112.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 109 udělala

- `native/Spanky.NativeCore/src/cpu_telemetry.rs` přebírá výběr CPU teploty,
  teploty desky, zatížení, efektivního taktu a package power. ABI `0x000D4500`,
  crate `13.29.0`, snapshot 104 B.
- `CpuTelemetrySelectionReducer` je native-first; managed tělo zůstalo funkčním
  fallbackem. Native selhání se fail-closed nepublikuje jako částečný mix.
- Zachováno `OrdinalIgnoreCase` nad UTF-16 jednotkami, priority senzorů,
  embedded NUL, osamocené surrogáty, absence hodnot a ties-to-even rounding.
- Probe: 4 096 scénářů, 262 144 addů, realistický pas 82 senzorů, 0 rozdílů.
- Benchmark 34 843 ms managed vs 93 223 ms native; alokace 1 840 064 vs
  2 760 064 B. Port je architekturní, žádné zrychlení se netvrdí.
- XAML, `MainWindow*`, vzhled, hardwarové I/O a čtyři AC `Never` se neměnily.

## Další krok

1. Měřit `AiProcessCpuEvidencePolicy` jako další čistý policy kandidát;
   nejdřív ověřit skutečné vstupy a call path, ne předpokládat zisk.
2. GPU telemetry reducer je samostatný budoucí kandidát.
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
- CoreTests zůstává na 9 zdrojích a 116 testech (24 v bráně + 92),
  QualityTests 43. Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
- Brána maže `artifacts/`; logovat mimo. `| tail` může skrýt exit kód, rozhoduje
  `RELEASE_OK` v logu a checkpoint. `Start-Process -Verb RunAs` pouštět přes
  `powershell.exe`; bez `-WindowStyle Hidden`, aby token zůstal elevated.
