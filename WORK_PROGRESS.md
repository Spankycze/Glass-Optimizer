## 17.125.0 - 24. 11. 2026, Dávka 123: AI write-admission brána nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:51 +01:
  Source `17.125.0`, VerifiedRelease `17.124.0`, Installed `17.124.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `1C96A11FB806EA5A7504396AAAEA2E994A3253BF737C8858AE7BC3E7E7E11DBD`.
- Dávka 122 je uzavřená content commitem `02aed61`, strict release 128,30 s
  s `RELEASE_OK`, instalací exit `0` a record commitem `5e16386`.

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
- NativeCore má 848 384 B a SHA
  `D1C435BFB5E2D151F92B2B4B7836A13CD734F3D36DB825A9D29C28047E5D24FA`.
  XAML, `MainWindow*`, hardwarové I/O a vzhled se neměnily.

### Další krok

- Zkontrolovat scoped diff, vytvořit content commit, spustit strict release
  `17.125.0`, nainstalovat SHA-ověřený Compact a provést read-back.
- Poté vytvořit record commit, aktualizovat živý stav a pokračovat dalším
  čistým jádrem. Debloater zůstává poslední; DNS a bufferblot mimo cyklus.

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
