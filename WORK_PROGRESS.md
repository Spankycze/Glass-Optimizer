## 17.144.0 - 25. 11. 2026, cleanup před strict gate

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 19:26 +01:
  Source `17.144.0`, VerifiedRelease `17.143.0`, Installed `17.143.0.0`.
- Record commit vydané 17.143.0 je `9a194fe`; handoff už neuvádí budoucí krok.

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

### Validace

- `build-test.ps1 -Force`, startup/section smokes, Rust check/Clippy/rustfmt prošly.
- CoreTests `116/116` (24 readonly + 92 cíleně), QualityTests `43/43`.
- Duplicate audit `241/169`, whitespace diff a PowerShell parse prošly.
- API compatibility gate hlásí `54` unreviewed removals. Všech 52 relevantních
  zdrojů má proti HEAD nula změn veřejných deklarací; jde o předchozí baseline
  drift od `1a6dd2a`, nikoli o tuto dávku. Baseline ani bránu jsem neoslabil.

### Další krok

1. Vytvořit scoped content commit bez build metadata po kontrole dirty sady.
2. Projít strict release gate Source `17.144.0` a vyžádat `RELEASE_OK`.
3. Nainstalovat SHA-ověřený Compact installer běžnou UAC cestou.
4. Ověřit EXE/Core/RuntimeHost/HKLM/NativeCore, živý stav a Source `17.145.0`;
   aktualizovat dokumentaci a vytvořit record commit.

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
