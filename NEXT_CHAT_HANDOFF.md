# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 21:25 +01:
  Source `17.122.0`, VerifiedRelease `17.121.0`, Installed `17.121.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 119 je vydaná a nainstalovaná jako `17.121.0`; content commit `ed6cb96`,
  record commit je tento záznam. Na desktopu je jeden Compact.
- Strict checkpoint je `kind=release`, `outcome=OK`, built `17.121.0`,
  source `17.122.0`; installer SHA
  `46003E6641EC4E3135347204FEA31499BBC40284196C63CEE5F0AA7169B571DA`.
- Instalace `INSTALL_PASS`: exit `0`, EXE/RuntimeHost/Core `FileVersion 17.121.0.0`,
  `ProductVersion 17.121.0+ed6cb963a1788b82144784453c574b47c1930fae`, HKLM `17.121.0`.
- Nainstalovaná NativeCore má 846 848 B a SHA
  `9DB5FA62F7BE30B5100D38C7B8107AB60504C4E3FF4EE53D3D51AF0A3BD11AE4`.
- `ui-state.json`, chybějící `user-feature-profile.json`, motiv `Dark` i generovaný
  `HardwareCache` zůstaly před/po instalaci beze změny.
- První řádek WORK_PROGRESS je `17.122.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 119 udělala

- `fan_watchdog_service_start.rs` přenesla sedm čistých rozhodnutí
  `FanWatchdogLoopPolicy` a `AiMaintenanceServiceStartPolicy` do Rustu.
  ABI `0x000D4F00`, crate `13.39.0`, sedm scalar exportů bez pointerů a bez `unsafe`.
- Zachovány jsou restart, periodicita, process-start shoda, heartbeat freshness,
  normalizace SCM start režimu, držení vlastníka a reason code blokace.
- Tick odčty používají `i128`, rozsah `DateTime` je kontrolovaný a tolerance `+2 s`
  zůstává přesná. Přetékající `AddSeconds(2)` vrací `-1` a používá managed fallback.
- C# zůstává native-first s funkčním managed fallbackem; veřejná API a call sites
  se neměnily. XAML, `MainWindow*`, hardwarové I/O a vzhled se neměnily.
- Probe: 4 096 scénářů, 28 982 porovnání, 0 rozdílů; 312 boundary, 17 raw guards,
  3 fallbacky. Benchmark 2,833 ms managed vs 4,929 ms native (1,74× pomalejší),
  obě cesty 0 B; žádné zrychlení se netvrdí.
- Rust check/Clippy/build, build-fast, CoreTests 116/116, QualityTests 43/43
  a strict release prošly.

## Další krok

1. Pokračovat dalším čistým managed jádrem bez I/O; Debloater zůstává poslední.
   DNS a bufferblot zůstávají mimo cyklus.
2. Před dalším releasem znovu spustit live gate a ověřit dirty sadu i installer SHA.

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
- Brána maže `artifacts/`; logovat mimo. `Start-Process -Verb RunAs` pouštět přes
  `powershell.exe`; bez `-WindowStyle Hidden`, aby token zůstal elevated.
