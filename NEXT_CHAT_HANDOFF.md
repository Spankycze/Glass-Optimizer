# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:26 +01:
  Source `17.124.0`, VerifiedRelease `17.123.0`, Installed `17.123.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Poslední ověřený Compact na desktopu je `17.123.0`, SHA
  `29866CA8D49022A34F48D14ABA6CA2BB5BD6461C04310C46155330657D1F145D`.
- Předchozí release je uzavřená record commitem `e5cb24a`.

## Co dávka 122 připravila

- `ai_experiment_lease.rs` přenesla wall-clock, monotonic a may-expire lease
  rozhodnutí do Rustu. ABI `0x000D5200`, crate `13.42.0`, tři scalar exporty.
- C# zůstává native-first s managed fallbackem. Živý file lease zůstává absolutní
  brankou; čas sám neumožní druhému experimentu začít mutace.
- Probe: 13 343 porovnání, 0 rozdílů; 15 hraničních vstupů, 75 raw guardů,
  tři fallback cesty. Benchmark 3,05× pomalejší; žádné zrychlení se netvrdí.
- `rustfmt`, Rust check/Clippy/build, build-fast, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.
- NativeCore SHA je
  `0B5CC15147819BC6F998FFCEE454943F51EEBCAFF0EEDC63ABA98794F5B02801`.

## Další krok

1. Vytvořit scoped content commit se zdroji, DLL, probe, CHANGELOG a aktualizovaným
   handoff/progress. Buildem vygenerované `.ai-state`, `CURRENT_STATE`,
   `Directory.Build.props` a `RESUME.md` do stage zahrnout až podle výsledku
   strict release.
2. Spustit strict release `17.124.0`; rozhoduje `RELEASE_OK` a checkpoint,
   ne pouze exit kód.
3. Nainstalovat SHA-ověřený Compact `--silent-install` přes UAC, ověřit
   EXE/RuntimeHost/Core/NativeCore/HKLM, vytvořit record commit a čistý strom.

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
