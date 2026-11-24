## 17.132.0 - 25. 11. 2026, Dávka 129 uzavřená: Fan queued-observation evidence nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 00:58 +01:
  Source `17.132.0`, VerifiedRelease `17.131.0`, Installed `17.131.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `0A958FB295AF3F0C3213226B05DBE470DC357D3271CB3335B77E37DD5552A541`.
- Content commit dávky je `6721d95`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.131.0`, `sourceVersion=17.132.0`.

### Co bylo dokončeno

- `fan_ai_tick_evidence.rs` přebírá čisté rozhodnutí, zda může FanAgent použít
  odložené CPU pozorování podle dvou freshness hranic a živé foreground identity.
  ABI `0x000D5900`, crate `13.49.0`, jeden scalar export bez pointerů a bez `unsafe`.
- Rust zachovává čtyřsekundové okno jako `40 000 000` DateTime ticků, ignoruje
  DateTime Kind a validuje flagy `0/1`, rozsah ticků i nepoužité argumenty
  chybějícího statusu. Neplatné raw vstupy vrací `-1`; FFI má `catch_unwind`.
- C# je native-first s přesným managed fallbackem. Fronta, timer, FanAgent
  a veškeré Windows I/O zůstávají managed.
- Differential probe: 408 378 porovnání, 0 rozdílů; 202 500 wrapper scénářů,
  3 375 DateTime Kind scénářů, 11 raw guardů a tři fallback cesty. Jde o
  architektonický port, ne slib zrychlení.
- `rustfmt`, `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings`,
  native build, Debug build, CoreTests 116/116 a QualityTests 43/43 prošly.
  XAML, `MainWindow*`, I/O, vzhled a čtyři AC `Never` se neměnily.

### Nasazení

- Compact `17.131.0` nainstalován `--silent-install` přes UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.131.0.0`; HKLM hlásí `17.131.0`.
- EXE SHA `3EA71C03B255FD11B76855CB108225F1720F9B59F665E8566DD18243CF574060`.
- RuntimeHost SHA `4B056AFED920EBDA1A65C32BFAA98A09C8DC05AE2FF654A18CA09C094DD44CA6`.
- Core SHA `ADA70AB02BB06579969636029A9290B1EE6EF6121BDC20B783B44EF2886D27DC`.
- NativeCore má 852 992 B, SHA
  `4767F535E0B0F31A4F4D9EA56756A29A5B23C15D2521BBCC700214B21EA64BAF`;
  nainstalovaná probe potvrdila ABI `0x000D5900` a 408 378/408 378 paritu.

### Další krok

- Vybrat další skutečné computation/state-machine jádro; nejprve ověřit caller,
  parity contract, absenci duplikátu a přínos portu. `HardwareInvalidationDebounce`
  už byl zamítnut jako atomický CAS predicate; `ProcessSamplingHistory` je odložen
  kvůli téměř duplicitnímu `AdaptiveProcessCpuHistory` a riziku pomalejšího FFI.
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
