## 17.131.0 - 25. 11. 2026, Dávka 128 uzavřená: Audio Enhancements ownership nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 00:39 +01:
  Source `17.131.0`, VerifiedRelease `17.130.0`, Installed `17.130.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `7958C735B628959BB272CB028A93187586E005CD4E2454A1FE653FACA0BCD121`.
- Content commit dávky je `ff81482`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.130.0`, `sourceVersion=17.131.0`.

### Co bylo dokončeno

- `audio_enhancements_ownership.rs` přebírá čisté rozhodnutí o snapshotu nového
  endpointu, aplikaci, ochraně nově zachyceného endpointu před externím přepnutím
  a obnovení původní hodnoty. ABI `0x000D5800`, crate `13.48.0`, jeden export.
- Rust validuje flagy `0/1`, kódy operací i nepoužité argumenty; neplatné raw
  vstupy vrací `-1`. FFI hranice má `catch_unwind`; registry I/O zůstává managed.
- C# je native-first s přesným managed fallbackem. Platný native `false` je
  oddělený od nedostupnosti exportu; staré ABI, chybějící export i nedostupná
  knihovna přepínají na původní managed rozhodnutí.
- Differential probe: 1 011 porovnání, 0 rozdílů; 336 wrapper scénářů,
  672 policy scénářů, šest hraničních hodnot, 15 raw guardů a tři fallback cesty.
  Jde o architektonický port, ne slib zrychlení.
- `rustfmt`, `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings`,
  native build, Debug build, CoreTests 116/116 a QualityTests 43/43 prošly.
  XAML, `MainWindow*`, I/O, vzhled a čtyři AC `Never` se neměnily.

### Nasazení

- Compact `17.130.0` nainstalován `--silent-install` přes UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.130.0.0`; HKLM hlásí `17.130.0`.
- EXE SHA `CE12546685F34F3CEA1C44C9138E12CFC97748BBA86527B5533836FBCC0B58C9`.
- RuntimeHost SHA `CA323B3317BF0B774F8A2A0B2F685ABD80012E4280666A0C0C60583A4AA0535E`.
- Core SHA `8143FD1696FDCEF0FCBB3910E7AA1299FA1234C2441DCCA11BEE49A192E3B87C`.
- NativeCore má 852 480 B, SHA
  `D15F0001E06CC052908AE0E31007B1CBAFEDEE586912432C9B7C59603CC7493E`;
  nainstalovaná probe potvrdila ABI `0x000D5800` a 1 011/1 011 paritu.

### Další krok

- Vybrat další skutečné computation/state-machine jádro; nejprve ověřit caller,
  parity contract, absenci duplikátu a přínos portu. Kandidáti z průzkumu:
  `HardwareInvalidationDebounce`, `ProcessSamplingHistory` a fan queued-observation
  evidence gate v `LatestOnlyAsyncWorkLane.CanUseEvidence`.
- Text nad drženým stringem neportovat jen pro čas. Žádné rozšiřování UI, I/O,
  živých systémových změn nebo test bloatu.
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
