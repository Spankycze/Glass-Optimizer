## 17.126.0 - 24. 11. 2026, Dávka 123 uzavřena: AI write-admission brána nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:57 +01:
  Source `17.126.0`, VerifiedRelease `17.125.0`, Installed `17.125.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `6EF2B16B8B7D6EAFE2A7A4A276E7F08D7A54317A87C1F85CFE5C317D0611BE90`.
- Content commit dávky je `2351b36`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.125.0`, `sourceVersion=17.126.0`.

### Co bylo dokončeno

- `ai_maintenance_boundary.rs` přebírá finální konjunkci AI write admission.
  ABI `0x000D5300`, crate `13.43.0`, jeden scalar export bez pointerů a `unsafe`.
  Freshness a workload resolution zůstávají na stávajících native exportech.
- Rust validuje šest raw flagů, oba `DateTimeKind`, workload, `NaN`/infinity,
  zápornou zátěž a přesnou hranici 5 %. Neplatné vstupy vrací `-1`;
  platná rozhodnutí jsou pouze `0/1`; FFI hranice má `catch_unwind`.
- C# je native-first s managed fallbackem. Držení AI experiment lease a live
  candidate revalidation zůstávají samostatnými absolutními branami.
- Differential probe: 26 080 porovnání, 0 rozdílů; 13 hraničních vstupů,
  20 raw guardů a tři fallback cesty. Benchmark 4,42× pomalejší; jde o
  architektonický port a žádné zrychlení se netvrdí.
- `rustfmt`, `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings`,
  native build, build-fast, CoreTests 116/116 a QualityTests 43/43 prošly.
  XAML, `MainWindow*`, hardwarové I/O a vzhled se neměnily.

### Nasazení

- Compact `17.125.0` nainstalován `--silent-install` přes UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.125.0.0`; HKLM hlásí `17.125.0`.
- EXE SHA `962281CE49159D7709DAA7294CB694A0A51185F7A6C76FDAE5ABBB8C9118255B`.
- RuntimeHost SHA `2B6C05FF7D247DFED87AF88E87D85741819049D289D3C71817C8BE933826A3B3`.
- Core SHA `5FF117BA10E81F89DCE51B1D2D8E4C3725D8F35A9FF42DF847322F0AD301B833`.
- NativeCore má 848 384 B a SHA
  `D1C435BFB5E2D151F92B2B4B7836A13CD734F3D36DB825A9D29C28047E5D24FA`.

### Další krok

- Vybrat další čisté managed rozhodovací/stavové jádro podle aktivního migračního
  plánu, implementovat native-first fallback, ověřit paritu a uzavřít release.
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
