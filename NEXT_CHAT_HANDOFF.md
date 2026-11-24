# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 00:39 +01:
  Source `17.131.0`, VerifiedRelease `17.130.0`, Installed `17.130.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `7958C735B628959BB272CB028A93187586E005CD4E2454A1FE653FACA0BCD121`.
- Dávka 128 je uzavřená content commitem `ff81482`, strict release
  `outcome=OK` pro `17.130.0` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- `audio_enhancements_ownership.rs` přebírá snapshot nového endpointu, apply,
  fresh-capture ochranu a restore decision. ABI `0x000D5800`, crate `13.48.0`,
  jeden scalar export bez pointerů a bez `unsafe`.
- Rust validuje flagy, operace i nepoužité argumenty; neplatné raw vstupy vrací
  `-1`. FFI hranice má `catch_unwind`. C# je native-first s přesným managed
  fallbackem; platné native `false` se nezaměňuje za nedostupný export.
- Probe: 1 011 porovnání, 0 rozdílů; 336 wrapper scénářů, 672 policy scénářů,
  šest hraničních hodnot, 15 raw guardů a tři fallback cesty. Jde o
  architektonický port, ne slib zrychlení.
- `rustfmt`, check/Clippy/native build, Debug build, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.
- Nasazené EXE/RuntimeHost/Core mají `17.130.0.0`, HKLM `17.130.0`.
  EXE SHA `CE12546685F34F3CEA1C44C9138E12CFC97748BBA86527B5533836FBCC0B58C9`;
  RuntimeHost `CA323B3317BF0B774F8A2A0B2F685ABD80012E4280666A0C0C60583A4AA0535E`;
  Core `8143FD1696FDCEF0FCBB3910E7AA1299FA1234C2441DCCA11BEE49A192E3B87C`.
  NativeCore má 852 480 B, SHA
  `D15F0001E06CC052908AE0E31007B1CBAFEDEE586912432C9B7C59603CC7493E`;
  nainstalovaná probe potvrdila ABI `0x000D5800` a 1 011/1 011 paritu.

## Další krok

1. Vybrat další skutečné computation/state-machine jádro a nejprve ověřit
   caller, parity contract, absenci duplikátu a přínos. Kandidáti:
   `HardwareInvalidationDebounce`, `ProcessSamplingHistory` a fan queued-observation
   evidence gate v `LatestOnlyAsyncWorkLane.CanUseEvidence`.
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
