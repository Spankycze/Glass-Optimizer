## 17.128.0 - 24. 11. 2026, Dávka 125 uzavřena: AI CPU admission nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 23:31 +01:
  Source `17.128.0`, VerifiedRelease `17.127.0`, Installed `17.127.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `CF1AC7E067DD0CDF6099D0F53989F2EB0CD60DD55CA203B491F436B2330E3C69`.
- Content commit dávky je `11689af`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.127.0`, `sourceVersion=17.128.0`.

### Co bylo dokončeno

- `ai_maintenance_cpu_admission.rs` přebírá osm čistých AI admission pravidel:
  klidovou evidenci, queue tweaků, bezpečnost trialu, obnovení trialu,
  recovery-only režim, volitelnou práci a tick interval. ABI `0x000D5500`,
  crate `13.45.0`, jeden scalar dispatcher bez pointerů a bez `unsafe`.
- Rust validuje flagy `0/1`, platný workload i nepoužité argumenty; neplatné raw
  vstupy vrací `-1`. Tick se clampuje do 5–240 sekund, recovery/CPU outage zachovává
  5s tick. FFI hranice má `catch_unwind`; žádné paniky nepřecházejí do C#.
- C# je native-first s přesným managed fallbackem. Zachován původní .NET
  short-circuit: `!realIdle` nebo workload vyžadující obnovu nevolá smoothness
  guard. Staré ABI, chybějící export i nedostupná knihovna přepínají na fallback.
- Differential probe: 706 porovnání, 0 rozdílů; 260 wrapper scénářů,
  398 policy scénářů, 10 hraničních vstupů, 69 raw guardů, tři fallback cesty
  a 14 ověření short-circuitu. Jde o architektonický port, ne slib zrychlení.
- `rustfmt`, `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings`,
  native build, build-fast, CoreTests 116/116 a QualityTests 43/43 prošly.
  XAML, `MainWindow*`, hardwarové I/O, vzhled a čtyři AC `Never` se neměnily.

### Nasazení

- Compact `17.127.0` nainstalován `--silent-install` přes UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.127.0.0`; HKLM hlásí `17.127.0`.
- EXE SHA `39C8F8FB3829D0EBAAD4E4AD76D44EED7F583570046B2EDC947BBDBA07AE6F75`.
- RuntimeHost SHA `0DC66689C605BB824760FEBFB73BEB9C51A6AE6ED8EEBCD6A0B68A99D0A60520`.
- Core SHA `71F44E6DCF13D95BD2296626F5777A667E35133BAE65F7B3B2C87E403A0FBCE1`.
- NativeCore má 849 920 B, SHA
  `EFF1C0C93C1D4F0F977DD8D167B9355E34D9B0FE405611A2A26971D8CF2DC80F`;
  nainstalovaná probe potvrdila ABI `0x000D5500` a 706/706 paritu.

### Další krok

- Vybrat další čisté AI/EPP rozhodovací jádro; nejprve ověřit caller, parity
  contract a skutečný přínos portu. Žádné rozšiřování UI, I/O nebo test bloatu.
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
