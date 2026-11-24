# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 20:03 UTC:
  Source `17.121.0`, VerifiedRelease `17.120.0`, Installed `17.120.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 118 je vydaná a nainstalovaná jako `17.120.0`; content commit `62a2ea2`,
  record commit je tento záznam. Na desktopu je jeden Compact.
- Strict gate vrátil `RELEASE_OK` za 130,27 s; installer SHA
  `839603C077122F15E7A641606C8BD791E2670AF265946BDF6942786BC1BFDC51`.
- Poslední checkpoint je `kind=release`, built `17.120.0`, source `17.121.0`.
  EXE/RuntimeHost/Core jsou `17.120.0.0`, HKLM `17.120.0`, installer exit `0`.
- Nainstalovaná NativeCore DLL má 846 336 B a SHA
  `D24E6C7EFC3DA8E110C22C2BA4AE7DAE5FCF8B7161B86399005A2C0743E309D0`.
- První řádek WORK_PROGRESS je `17.121.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 118 udělala

- `ai_adaptive_process_scan.rs` přenesla pět čistých rozhodnutí
  `AiAdaptiveProcessScanPolicy` do Rustu. ABI `0x000D4E00`, crate `13.38.0`,
  pět scalar exportů bez pointerů a bez `unsafe`.
- Zachovány jsou 2/3/4/5/15s kadenci, `NaN`/infinity fast path, nulový baseline,
  přesné dvojité převody timestampů, hranice `<=60s` a `<interval`, stejné HWND/PID
  a okamžité odmítnutí smíšeného foreground snapshotu.
- C# zůstává native-first s funkčním managed fallbackem. Veřejná interna API
  ani call sites v `AdaptivePowerRuntimeService` se neměnily.
- Probe: 4 096 scénářů, 26 355 porovnání, 0 rozdílů; 1 779 boundary, 9 raw guards,
  3 fallbacky. Benchmark 19,023 ms managed vs 30,866 ms native (1,62× pomalejší),
  obě cesty 40 B; žádné zrychlení se netvrdí.
- Rust check/Clippy/build, build-fast, CoreTests 116/116, QualityTests 43/43
  a strict release prošly. XAML, `MainWindow*`, hardwarové I/O a vzhled se neměnily.
- Uživatelská nastavení zůstala beze změny: `ui-state.json`, chybějící
  `user-feature-profile.json` a motiv `Dark`. `HardwareCache` se očekávaně obnovila;
  jde o generované obálky `savedUtc`/fingerprint, nikoli o uživatelská nastavení.

## Další krok

1. Pokračovat dalším čistým managed jádrem bez I/O; Debloater zůstává poslední.
   DNS a bufferbloat zůstávají mimo cyklus.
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
