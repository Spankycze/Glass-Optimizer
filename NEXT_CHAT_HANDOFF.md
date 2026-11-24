# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 23:13 +01:
  Source `17.127.0`, VerifiedRelease `17.126.0`, Installed `17.126.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `58286C5C05216FF0CBB9ADE6A493F8D27EBBD48CFBA8505EDE30220F1F76145C`.
- Dávka 124 je uzavřená content commitem `6d0c914`, strict release
  `outcome=OK` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- Finální AI telemetry agreement je v `ai_maintenance_telemetry.rs`.
  ABI `0x000D5400`, crate `13.44.0`, jeden scalar export; CPU validity a freshness
  zůstávají na stávajících native cestách.
- C# je native-first s managed fallbackem. Zachována UTC/finite/tolerance `0.11`,
  shoda flagů i původní CPU short-circuit; neplatné raw vstupy vrací `-1`.
- Probe: 77 346 porovnání, 0 rozdílů; 14 hraničních vstupů, 19 raw guardů,
  tři fallback cesty. Jde o architektonický port, ne slib zrychlení.
- `rustfmt`, check/Clippy/native build, build-fast, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.
- Nasazené EXE/RuntimeHost/Core mají `17.126.0.0`, HKLM `17.126.0`.
  NativeCore má 848 896 B a SHA
  `203F110A9C953E86F7535C889B197F9586272A96218EB808998B8CA8D66E90F4`.

## Další krok

1. Prozkoumat `AiMaintenanceCpuAdmissionPolicy` jako další čisté AI jádro;
   text nad drženým stringem neportovat jen pro čas.
2. Implementovat native-first s kompletním managed fallbackem, differential
   probe a existujícími cílenými testy; žádné nové testovací soubory.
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
