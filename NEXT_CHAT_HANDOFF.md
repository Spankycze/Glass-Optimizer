# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 00:58 +01:
  Source `17.132.0`, VerifiedRelease `17.131.0`, Installed `17.131.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `0A958FB295AF3F0C3213226B05DBE470DC357D3271CB3335B77E37DD5552A541`.
- Dávka 129 je uzavřená content commitem `6721d95`, strict release
  `outcome=OK` pro `17.131.0` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- `fan_ai_tick_evidence.rs` přebírá fan queued-observation evidence gate pro dvě
  freshness hranice a živou foreground identitu. ABI `0x000D5900`, crate `13.49.0`,
  jeden scalar export bez pointerů a bez `unsafe`; fronta, timer a I/O zůstávají managed.
- Čtyřsekundové okno je přesně `40 000 000` DateTime ticků. Rust validuje flagy,
  ticky i nepoužité argumenty statusu; C# má kompletní managed fallback.
- Probe: 408 378 porovnání, 0 rozdílů; 202 500 wrapper scénářů,
  3 375 DateTime Kind scénářů, 11 raw guardů a tři fallback cesty.
- `rustfmt`, check/Clippy/native build, Debug build, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.
- Nasazené EXE/RuntimeHost/Core mají `17.131.0.0`, HKLM `17.131.0`.
  EXE SHA `3EA71C03B255FD11B76855CB108225F1720F9B59F665E8566DD18243CF574060`;
  RuntimeHost `4B056AFED920EBDA1A65C32BFAA98A09C8DC05AE2FF654A18CA09C094DD44CA6`;
  Core `ADA70AB02BB06579969636029A9290B1EE6EF6121BDC20B783B44EF2886D27DC`.
  NativeCore má 852 992 B, SHA
  `4767F535E0B0F31A4F4D9EA56756A29A5B23C15D2521BBCC700214B21EA64BAF`;
  nainstalovaná probe potvrdila ABI `0x000D5900` a 408 378/408 378 paritu.

## Další krok

1. Vybrat další skutečné computation/state-machine jádro a nejprve ověřit
   caller, parity contract, absenci duplikátu a přínos. `HardwareInvalidationDebounce`
   už byl zamítnut; `ProcessSamplingHistory` je odložen kvůli duplicitní historii
   a riziku pomalejšího per-process FFI.
2. Implementovat native-first s kompletním managed fallbackem a differential
   probe; používat stávající cílené testy, žádné nové testovací soubory.
3. Po ověření vytvořit scoped commit, strict release, SHA-ověřenou instalaci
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
