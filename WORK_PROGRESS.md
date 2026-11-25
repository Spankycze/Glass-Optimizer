## 17.145.0 - 25. 11. 2026, po vydání a nasazení 17.144.0

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 19:35 +01:
  Source `17.145.0`, VerifiedRelease `17.144.0`, Installed `17.144.0.0`.
- Na ploše je jeden Compact installer; SHA
  `BB56E3172CC0C6E3E39F40619736C73F2E71CA97CD48121CE0BED0D6DB87C093`.
- Content commit cleanupu je `1004c7a`; tento zápis uzavírá release record.

### Co bylo dokončeno

- Odstraněny mrtvé Apps/Winhance UI části, wrappery, helper typy, prázdné CLI
  smoke větve a 18 sledovaných zdrojů izolovaného NativeBootstrap prototype.
  Živé panely, Software Updater core, bin/obj a cizí práce zůstaly zachované.
- Sedm duplikátních katalogových ID a čtyři registry targets konsolidované
  sdílenou továrnou; UI skupiny a samostatné instance zůstaly nezměněné.
- Opraveny tři fail-closed chyby: externí obnova, persistence recovery stavu
  a chyba task inventáře už nemohou vytvořit falešný bezpečný verdikt.
- NativeCore crate `13.60.0`, ABI `0x000D6400`; odstraněno `14` mrtvých FFI
  exportů a C# wrapperů. Inventura `467/467`, žádné nevolané P/Invoke ani wrappery.
- Opraveny relativní roots launcherů, .NET 11 release RID a explicitní opt-in
  mazání nečekaných GitHub release assets. Indexy byly přegenerovány.
- Strict gate `17.144.0` skončil `RELEASE_OK` za `146,33 s`. SHA-ověřená Compact
  instalace skončila kódem `0`; EXE/Core/RuntimeHost mají `17.144.0.0`, HKLM
  `17.144.0`. NativeCore SHA
  `A84CAA0129758582DCB307F323F3683A1FAA05411D2BF02FB36C468261A0F225`
  sedí se zdrojem a runtime ABI je `0x000D6400`.

### Validace

- `build-test.ps1 -Force`, startup/section smokes, Rust check/Clippy/rustfmt prošly.
- CoreTests `116/116` (24 readonly + 92 cíleně), QualityTests `43/43`.
- Duplicate audit `241/169`, whitespace diff a PowerShell parse prošly.
- API compatibility gate hlásí `54` unreviewed removals. Všech 52 relevantních
  zdrojů má proti HEAD nula změn veřejných deklarací; jde o předchozí baseline
  drift od `1a6dd2a`, nikoli o tuto dávku. Baseline ani bránu jsem neoslabil.

### Další krok

1. Po kontrole diffu a indexů vytvořit scoped record commit pro nasazenou 17.144.0.
2. Navázat další měřenou dávkou ze Source `17.145.0`; před jakýmkoli dalším
   statusem nebo release znovu použít live gate a nejčerstvější handoff.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v guard skriptu. Živý power plán nedlábit.
- UI, XAML a vzhled neměnit. Žádné diagnostické panely, nové metriky ani
  duplicate controls. Žádné živé změny NIC, DNS, registry, driverů, služeb či
  browser profilů; žádný RAM cleanup.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
