# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 23:50 +01:
  Source `17.129.0`, VerifiedRelease `17.128.0`, Installed `17.128.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `B4FF51752468B121C49F28DB10EAF7D9537E47C8BCCEF9DC826091E4E1C769D4`.
- Dávka 126 je uzavřená content commitem `f11658d`, strict release
  `outcome=OK` za 130,24 s a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- Maintenance interval a cloud-upload gate jsou v
  `ai_automatic_workload_safety.rs`. ABI `0x000D5600`, crate `13.46.0`, jeden
  scalar dispatcher bez pointerů a bez `unsafe`.
- Rust validuje flagy, smoothness stav a konzistenci absence/freshness;
  neplatné raw vstupy vrací `-1`. FFI hranice má `catch_unwind`.
- C# je native-first s managed fallbackem. Zachováno původní .NET
  short-circuit pořadí: workload floor před freshness a background sync před
  smoothness kontrolou. Staré ABI i chybějící knihovna/export přepínají na
  fallback; bez NativeCore zůstává fail-closed chování.
- Probe: 5 407 porovnání, 0 rozdílů; 176 wrapper scénářů, 5 376 policy scénářů,
  10 hraničních vstupů, 31 raw guardů, tři fallback cesty a 12 short-circuitů.
- `rustfmt`, check/Clippy/native build, build-fast, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.
- Nasazené EXE/RuntimeHost/Core mají `17.128.0.0`, HKLM `17.128.0`.
  EXE SHA `F7B8C2CE87AFDF30E617F6A2E86B7A01751E3CC196E0E4FBEF7D3FD4EEC14F84`;
  RuntimeHost `88D989F7D08E3792C49917E44CCDE98A2973AF34AB923CD06EEAE5F109322E39`;
  Core `53C662845B1357FDD2877B832836ADB566F856F267E6919CC2E3C0E5D0FA1CF2`.
  NativeCore má 849 920 B, SHA
  `4A178E1665EB12569C4F74B3170CFBC1B21279A7616FE3CD61FA66E1D86FD1F0`;
  instalovaná probe potvrdila ABI `0x000D5600` a 5 407/5 407 paritu.

## Další krok

1. Vybrat další čisté AI/EPP rozhodovací jádro; ověřit caller, parity contract
   a skutečný přínos portu. Text nad drženým stringem neportovat jen pro čas.
2. První kandidát je `AiMaintenanceReferenceTransitionPolicy`; před portem
   zkontrolovat překryv service/task bloků a restore-readback reason kódů
   s `ai_journal.rs` a `ai_gates.rs`.
3. Implementovat native-first s kompletním managed fallbackem a differential
   probe; používat stávající cílené testy, žádné nové testovací soubory.
4. Po ověření vytvořit scoped commit, strict release, SHA-ověřenou instalaci
   a record commit. Debloater až nakonec; DNS a bufferblot mimo cyklus.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML a veškerý `MainWindow*` code-behind = vzhled. Žádné UI redesign,
  diagnostické panely, nové metriky ani duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
