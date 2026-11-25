# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 02:04 +01:
  Source `17.135.0`, VerifiedRelease `17.134.0`, Installed `17.134.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `E85A622458EDC998F62BC7CC02421E51F6E855571CFE70B1D86E72141770CDA9`.
- Dávka 132 je uzavřená content commitem `900665e`, strict release
  `outcome=OK` pro `17.134.0` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- Klasifikace tlaku `AiSystemSmoothnessGuardService.Evaluate` a predikát
  `ValidDiskLatencyPressure` jsou v `ai_smoothness.rs` za ABI `0x000D5C00`,
  crate `13.52.0`. Jeden scalar export vrací stav, druhý disk-latency verdict.
- Rust zachovává pořadí Unknown, memory, CPU, single-core, gaming, disk pressure
  a disk latency, nullable presence flagy, `NaN`/infinity/signed-zero pravidla
  a tři konzistentní vzorky. Neplatné raw flagy vrací `-1`; FFI má
  `catch_unwind`, bez pointerů a `unsafe`.
- C# používá společnou native-first politiku s přesným managed fallbackem pro
  starší ABI, chybějící export a nedostupný NativeCore. České texty, telemetrie,
  recovery, JSON, XAML a vzhled zůstávají managed.
- Probe: 77 138 scénářů, 462 834 porovnání, 0 rozdílů, 27 138 hraničních vstupů,
  10 raw guardů a tři fallback cesty. Stejný výsledek potvrdila i nainstalovaná DLL.
- `rustfmt`, check/Clippy/native build, Debug build, CoreTests 116/116 a
  QualityTests 43/43 prošly. Strict release trval `118,94 s`.
- Nasazené EXE/RuntimeHost/Core mají FileVersion `17.134.0.0`, HKLM `17.134.0`.
  EXE SHA `192D715124E5996AFAC7E38B90F5F21D8B5F197C71502308A60F6D86EEB67EA7`;
  RuntimeHost `A318A72507EC65471C46B9F0476BB4537266C311B078950C0C67ADDD160DF2F0`;
  Core `2C2BC595B65C5A195CF1DCF04FAF5DA441326DD5673883C30397FA84A35298A1`.
  NativeCore má 854 528 B, SHA
  `13D9C5814D4533BDA0BC1E22C20B1AF9380B0A21C8646456937ED0685B476F21`.

## Další krok

1. Auditovat časové/recovery predikáty `IsSampleGapResetRequired`,
   `RecoveryAllowsExperiment` a `RecoveryRemainingSeconds`; nejprve ověřit
   callers, přesný DateTime/tick kontrakt, absenci duplikátu a přínos portu.
2. Implementovat nejmenší kompletní native-first řez s managed fallbackem a
   differential probe; používat stávající cílené testy, žádné nové testovací soubory.
3. Po ověření vytvořit scoped commit, strict release, SHA-ověřenou instalaci
   a record commit. Debloater až nakonec; DNS a bufferblot mimo cyklus.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML a vzhled neměnit. Žádné diagnostické panely, nové metriky ani
  duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
