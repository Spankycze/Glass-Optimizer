## 17.127.0 - 24. 11. 2026, Dávka 124 uzavřena: AI telemetry agreement nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 23:13 +01:
  Source `17.127.0`, VerifiedRelease `17.126.0`, Installed `17.126.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `58286C5C05216FF0CBB9ADE6A493F8D27EBBD48CFBA8505EDE30220F1F76145C`.
- Content commit dávky je `6d0c914`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.126.0`, `sourceVersion=17.127.0`.

### Co bylo dokončeno

- `ai_maintenance_telemetry.rs` přebírá finální telemetry agreement:
  platnost CPU, freshness statusu, UTC, shoda `RealIdle`/`GameActive` a tolerance
  `0.11` procentního bodu. ABI `0x000D5400`, crate `13.44.0`, scalar export.
- Rust validuje sedm raw flagů a oba `DateTimeKind`; neplatné raw argumenty
  vrací `-1`. `NaN`/infinity a chybějící status jsou platné rozhodnutí `0`.
  FFI hranice má `catch_unwind`; žádné paniky nepřecházejí do C#.
- C# je native-first s přesným managed fallbackem. Zachován původní CPU
  short-circuit, včetně `DateTime.MaxValue`; status load nemá nový rozsah 0–100.
- Differential probe: 77 346 porovnání, 0 rozdílů; 14 hraničních vstupů,
  19 raw guardů a tři fallback cesty. Jde o architektonický port, ne slib časového zisku.
- `rustfmt`, `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings`,
  native build, build-fast, CoreTests 116/116 a QualityTests 43/43 prošly.
  XAML, `MainWindow*`, hardwarové I/O a vzhled se neměnily.

### Nasazení

- Compact `17.126.0` nainstalován `--silent-install` přes UAC, exit `0`.
  Artefakt nemá Authenticode podpis; přijetí stálo na ověřeném checkpointu a SHA.
- EXE, RuntimeHost i Core mají FileVersion `17.126.0.0`; HKLM hlásí `17.126.0`.
- EXE SHA `C9EB48D27075A64B18A88DFB6EC5592B08FA9E1F32637E4E94A8D09F2FB98507`.
- RuntimeHost SHA `34A0637DE075077656D469DD678CEE56820B240D30A956198D1EE1D483B78333`.
- Core SHA `362EB00CE56B5F54A4498DE3AE193021BEDCB69AD8F3DC7D5AB56C19BF6C253B`.
- NativeCore má 848 896 B, SHA
  `203F110A9C953E86F7535C889B197F9586272A96218EB808998B8CA8D66E90F4`
  a nainstalovaná probe potvrdila ABI `0x000D5400` i 77 346/77 346 paritu.

### Další krok

- Prozkoumat `AiMaintenanceCpuAdmissionPolicy` jako další čisté AI rozhodovací
  jádro; nejprve ověřit caller a parity contract, bez rozšiřování UI nebo I/O.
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
