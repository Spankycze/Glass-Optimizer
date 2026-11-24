# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 00:14 +01:
  Source `17.130.0`, VerifiedRelease `17.129.0`, Installed `17.129.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `DC78321A8EEF45514E0ECA592E625CD63406D2788C8C1AE36089A7F3B32FBB4F`.
- Dávka 127 je uzavřená content commitem `4ffcab7`, strict release
  `outcome=OK` pro `17.129.0` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- `ai_scheduler_evidence.rs` přebírá eligibility, queued-probe freshness,
  cadence/retry, wake budget, kompletitu evidence, severe-jitter/defer gate
  a interpolované P95. ABI `0x000D5700`, crate `13.47.0`, tři exporty.
- C# je native-first s přesným managed fallbackem. Staré ABI, chybějící export
  i nedostupná knihovna přepínají na fallback; platné native `false` se
  nezaměňuje za neplatný raw vstup `-1`. FFI hranice má `catch_unwind`.
- Probe: 55 513 porovnání, 0 rozdílů; 21 287 wrapper scénářů, 34 206 policy
  scénářů, 12 hraničních vstupů, 35 raw guardů, šest fallbacků a osm
  short-circuitů. Jde o architektonický port, ne slib zrychlení.
- `rustfmt`, check/Clippy/native build, build-fast, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.
- Nasazené EXE/RuntimeHost/Core mají `17.129.0.0`, HKLM `17.129.0`.
  EXE SHA `36154854B0D496C8D1EE310EFDFA8D96BF61CEE5FAA7C00704F69328DB24EADB`;
  RuntimeHost `306D74EDE6BFDAFCDC87E94B92A5E86C16FB3641A5CE0E7F8250ADEADC4A45C0`;
  Core `B80689DB976F55C08A43DDFE2F09E77C0F89F54875DB13BA02BB141C614375DD`.
  NativeCore má 851 968 B, SHA
  `90320D773CD006C195259C4C36C2CC16872E0B92336DEEE996419F05AC48C68A`;
  nainstalovaná probe potvrdila ABI `0x000D5700` a 55 513/55 513 paritu.

## Další krok

1. Vybrat další skutečné computation/state-machine jádro; ověřit caller,
   parity contract a přínos portu. Text nad drženým stringem neportovat jen
   pro čas. `AiMaintenanceReferenceTransitionPolicy` je zastaralý kandidát,
   protože se překrývá s již existujícími policy bloky.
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
