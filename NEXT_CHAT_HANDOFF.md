# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:17 +01:
  Source `17.124.0`, VerifiedRelease `17.123.0`, Installed `17.123.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Poslední ověřený Compact na desktopu je `17.123.0`, SHA
  `29866CA8D49022A34F48D14ABA6CA2BB5BD6461C04310C46155330657D1F145D`.
- Source `17.124.0` je automatický bump po strict release, ne nový build.
- První řádek WORK_PROGRESS je `17.124.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 121 uzavřela

- `ai_maintenance_scheduling.rs` přenesla aktivní observaci, kadenci čtení,
  scope rozhodnutí a rotaci service/task/driver do Rustu. ABI `0x000D5100`,
  crate `13.41.0`, pět exportů.
- C# zůstává native-first s managed fallbackem. Status texty, `TimeSpan`,
  `Kinds` a kolekční journalové metody zůstávají managed.
- Probe: 37 741 porovnání, 0 rozdílů; 9 boundary, 45 raw guardů, tři fallbacky.
  Benchmark 3,24× pomalejší; žádné zrychlení se netvrdí.
- Rust check/Clippy/build, build-fast, CoreTests 116/116 a QualityTests 43/43
  prošly. XAML, `MainWindow*`, I/O, vzhled a nastavení Windows se neměnily.
- Content commit `5b747b0`; strict release `17.123.0` a instalace jsou hotové.
  EXE/RuntimeHost/Core/HKLM jsou `17.123.0(.0)`, installer exit `0`.
- NativeCore SHA je
  `B68A838E311FA15A33F79EBA37ABCAECF34125E014C73FF1FE99CDF8F7F0149C`.

## Další krok

1. Dokončit record commit a ověřit čistý working tree.
2. Pokračovat dalším čistým managed jádrem bez I/O; Debloater zůstává poslední.
   DNS a bufferblot zůstávají mimo cyklus.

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
