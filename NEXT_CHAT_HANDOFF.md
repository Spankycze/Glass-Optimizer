# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 23:31 +01:
  Source `17.128.0`, VerifiedRelease `17.127.0`, Installed `17.127.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `CF1AC7E067DD0CDF6099D0F53989F2EB0CD60DD55CA203B491F436B2330E3C69`.
- Dávka 125 je uzavřená content commitem `11689af`, strict release
  `outcome=OK` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- Osm čistých AI CPU admission pravidel je v
  `ai_maintenance_cpu_admission.rs`. ABI `0x000D5500`, crate `13.45.0`, jeden
  scalar dispatcher bez pointerů a bez `unsafe`.
- Rust validuje flagy `0/1`, workload i nepoužité argumenty; neplatné raw vstupy
  vrací `-1`. Tick je clampovaný 5–240 sekund, recovery/CPU outage mají 5s tick.
  FFI hranice má `catch_unwind`.
- C# je native-first s managed fallbackem. Zachován .NET short-circuit:
  `!realIdle` nebo restore workload nevolá smoothness guard. Staré ABI a chybějící
  knihovna/export přepínají na fallback.
- Probe: 706 porovnání, 0 rozdílů; 260 wrapper scénářů, 398 policy scénářů,
  10 hraničních vstupů, 69 raw guardů, tři fallback cesty a 14 short-circuitů.
- `rustfmt`, check/Clippy/native build, build-fast, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.
- Nasazené EXE/RuntimeHost/Core mají `17.127.0.0`, HKLM `17.127.0`.
  EXE SHA `39C8F8FB3829D0EBAAD4E4AD76D44EED7F583570046B2EDC947BBDBA07AE6F75`;
  RuntimeHost `0DC66689C605BB824760FEBFB73BEB9C51A6AE6ED8EEBCD6A0B68A99D0A60520`;
  Core `71F44E6DCF13D95BD2296626F5777A667E35133BAE65F7B3B2C87E403A0FBCE1`.
  NativeCore má 849 920 B, SHA
  `EFF1C0C93C1D4F0F977DD8D167B9355E34D9B0FE405611A2A26971D8CF2DC80F`;
  instalovaná probe potvrdila ABI `0x000D5500` a 706/706 paritu.

## Další krok

1. Vybrat další čisté AI/EPP rozhodovací jádro; ověřit caller, parity contract
   a skutečný přínos portu. Text nad drženým stringem neportovat jen pro čas.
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
