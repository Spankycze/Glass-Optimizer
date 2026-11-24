# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 17:04:
  Source `17.113.0`, VerifiedRelease `17.112.0`, Installed `17.112.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 110 je vydaná a nainstalovaná. Obsahový commit `364874e`;
  strict brána `RELEASE_OK total=136,18s`.
- Instalátor `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  SHA `0384B9686FD0439F8E5D9E9E312BF3A2F2C26EE9A156C451A04CC40B40B06530`;
  na desktopu je jediný Compact installer.
- `--silent-install` přes UAC doběhl exit 0. EXE i RuntimeHost `17.112.0.0`,
  HKLM `SpankyhoOptimizer` `17.112.0`, DLL
  `B5072239EB4B92933866016FE50762962D29556BFFF7759B360B6B76C16BA608`
  / 824 832 B; zdroj i instalace mají stejný hash.
- CoreTests 116/116, QualityTests 43/43. První řádek WORK_PROGRESS je po bumpu
  nastavený na `17.113.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 110 udělala

- `native/Spanky.NativeCore/src/ai_process_cpu.rs` přebírá porovnatelnost CPU
  counter, reprezentativní pokrytí, pokrytí foregroundu a výpočet procent.
  ABI `0x000D4600`, crate `13.30.0`.
- `AiProcessCpuEvidencePolicy` je native-first; managed tělo zůstalo funkčním
  fallbackem. Platný native `false`/`null` se nepřepisuje fallbackem.
- Zachovány `TimeSpan` ticks, tolerance counteru, instances gate, nullable
  výsledek, clamp a `.NET Math.Round` ties-to-even.
- Probe: 5 860 counter, 7 624 coverage a 22 096 percent případů, 0 rozdílů;
  reálný snapshot 330 procesů a šest percentních callů.
- Benchmark 46 262 ms managed vs 73 877 ms native. Port je architekturní,
  žádné zrychlení se netvrdí.
- XAML, `MainWindow*`, vzhled, hardwarové I/O a čtyři AC `Never` se neměnily.

## Další krok

1. Měřit GPU telemetry reducer jako samostatný čistý kandidata; nejdřív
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
