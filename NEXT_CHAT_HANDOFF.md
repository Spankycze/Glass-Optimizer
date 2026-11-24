# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:08 +01:
  Source `17.123.0`, VerifiedRelease `17.122.0`, Installed `17.122.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Poslední ověřený Compact na desktopu je `17.122.0`, SHA
  `4D9AACEE900BC7098996F54B4389F3BD5B429C8AAC2CD092AC626A5A5BABB22C`.
- Zdroj `17.123.0` zatím není vydán ani nasazen.
- První řádek WORK_PROGRESS je `17.123.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 121 udělala

- `ai_maintenance_scheduling.rs` přnesla aktivní observaci, kadenci čtení,
  scope rozhodnutí a rotaci service/task/driver do Rustu. ABI `0x000D5100`,
  crate `13.41.0`, pět exportů.
- C# zůstává native-first s managed fallbackem. Status texty, `TimeSpan`,
  `Kinds` a kolekční journalové metody zůstávají managed.
- Probe: 37 741 porovnání, 0 rozdílů; 9 boundary, 45 raw guardů, tři fallbacky.
  Benchmark 3,24× pomalejší; žádné zrychlení se netvrdí.
- Rust check/Clippy/build, build-fast, CoreTests 116/116 a QualityTests 43/43
  prošly. XAML, `MainWindow*`, I/O, vzhled a nastavení Windows se neměnily.

## Další krok

1. Vytvořit scoped content commit, znovu spustit live gate a provést strict
   release `17.123.0`. Následně nainstalovat SHA-ověřený Compact přes UAC,
   ověřit binárky/HKLM a vytvořit record commit.
2. Po uzavření pokračovat dalším čistým managed jádrem; Debloater zůstává poslední.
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
