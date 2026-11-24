# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:57 +01:
  Source `17.126.0`, VerifiedRelease `17.125.0`, Installed `17.125.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `6EF2B16B8B7D6EAFE2A7A4A276E7F08D7A54317A87C1F85CFE5C317D0611BE90`.
- Dávka 123 je uzavřená content commitem `2351b36`, strict release
  `outcome=OK` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- Finální AI write-admission konjunkce je v `ai_maintenance_boundary.rs`.
  ABI `0x000D5300`, crate `13.43.0`, jeden scalar export; freshness a workload
  resolution zůstaly na stávajících native cestách.
- C# je native-first s managed fallbackem. Live experiment lease a candidate
  revalidation zůstávají samostatnými branami.
- Probe: 26 080 porovnání, 0 rozdílů; 13 hraničních vstupů, 20 raw guardů,
  tři fallback cesty. Benchmark 4,42× pomalejší; žádné zrychlení se netvrdí.
- `rustfmt`, check/Clippy/native build, build-fast, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.
- Nasazené EXE/RuntimeHost/Core mají `17.125.0.0`, HKLM `17.125.0`.
  NativeCore má 848 384 B a SHA
  `D1C435BFB5E2D151F92B2B4B7836A13CD734F3D36DB825A9D29C28047E5D24FA`.

## Další krok

1. Vybrat další čisté managed rozhodovací/stavové jádro podle aktivního
   migračního plánu; text nad drženým stringem neportovat jen pro čas.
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
