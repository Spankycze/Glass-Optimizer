## 17.129.0 - 24. 11. 2026, Dávka 126 uzavřená: automatic workload safety nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 23:50 +01:
  Source `17.129.0`, VerifiedRelease `17.128.0`, Installed `17.128.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `B4FF51752468B121C49F28DB10EAF7D9537E47C8BCCEF9DC826091E4E1C769D4`.
- Content commit dávky je `f11658d`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.128.0`, `sourceVersion=17.129.0`.

### Co bylo dokončeno

- `ai_automatic_workload_safety.rs` přebírá složení maintenance intervalu a
  cloud-upload gate. ABI `0x000D5600`, crate `13.46.0`, jeden scalar dispatcher
  bez pointerů a bez `unsafe`.
- Rust validuje flagy `0/1`, smoothness stav a konzistenci absence/freshness;
  neplatné raw vstupy vrací `-1`. Interval clampuje 45–240 sekund. FFI hranice
  má `catch_unwind`; žádné paniky nepřecházejí do C#.
- C# je native-first s přesným managed fallbackem. Zachováno původní .NET
  short-circuit pořadí: workload floor před freshness a background sync před
  smoothness kontrolou. Staré ABI, chybějící export i nedostupná knihovna
  přepínají na fallback; bez NativeCore zůstává fail-closed chování.
- Differential probe: 5 407 porovnání, 0 rozdílů; 176 wrapper scénářů,
  5 376 policy scénářů, 10 hraničních vstupů, 31 raw guardů, tři fallback cesty
  a 12 ověření short-circuitu. Jde o architektonický port, ne slib zrychlení.
- `rustfmt`, `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings`,
  native build, build-fast, CoreTests 116/116 a QualityTests 43/43 prošly.
  Strict release prošel za 130,24 s. XAML, `MainWindow*`, I/O, vzhled a čtyři
  AC `Never` se neměnily.

### Nasazení

- Compact `17.128.0` nainstalován `--silent-install` přes UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.128.0.0`; HKLM hlásí `17.128.0`.
- EXE SHA `F7B8C2CE87AFDF30E617F6A2E86B7A01751E3CC196E0E4FBEF7D3FD4EEC14F84`.
- RuntimeHost SHA `88D989F7D08E3792C49917E44CCDE98A2973AF34AB923CD06EEAE5F109322E39`.
- Core SHA `53C662845B1357FDD2877B832836ADB566F856F267E6919CC2E3C0E5D0FA1CF2`.
- NativeCore má 849 920 B, SHA
  `4A178E1665EB12569C4F74B3170CFBC1B21279A7616FE3CD61FA66E1D86FD1F0`;
  nainstalovaná probe potvrdila ABI `0x000D5600` a 5 407/5 407 paritu.

### Další krok

- Vybrat další čisté AI/EPP rozhodovací jádro; nejprve ověřit caller, parity
  contract a skutečný přínos portu. První kandidát je
  `AiMaintenanceReferenceTransitionPolicy`; před portem zkontrolovat překryv
  s `ai_journal.rs` a `ai_gates.rs`. Žádné rozšiřování UI, I/O nebo test bloatu.
- Debloater zůstává poslední; DNS a bufferblot zůstávají mimo cyklus.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v guard skriptu. Živý power plán nedlábit.
- Žádné živé změny NIC, DNS, registry, driverů, služeb ani browser profilů;
  žádný RAM cleanup. Nainstalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
