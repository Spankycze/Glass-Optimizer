# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:39 +01:
  Source `17.125.0`, VerifiedRelease `17.124.0`, Installed `17.124.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `1C96A11FB806EA5A7504396AAAEA2E994A3253BF737C8858AE7BC3E7E7E11DBD`.
- Dávka 122 je uzavřená content commitem `02aed61`, strict release 128,30 s
  (`RELEASE_OK`) a instalací exit `0`.

## Co je hotovo

- `ai_experiment_lease.rs` přenesla wall-clock, monotonic a may-expire lease
  rozhodnutí do Rustu. ABI `0x000D5200`, crate `13.42.0`, tři scalar exporty.
- C# zůstává native-first s managed fallbackem. Živý file lease zůstává absolutní
  brankou; čas sám neumožní druhému experimentu začít mutace.
- Probe: 13 343 porovnání, 0 rozdílů; 15 hraničních vstupů, 75 raw guardů,
  tři fallback cesty. Benchmark 3,05× pomalejší; žádné zrychlení se netvrdí.
- `rustfmt`, Rust check/Clippy/build, build-fast, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.
- Nasazené EXE/RuntimeHost/Core mají `17.124.0.0`, HKLM `17.124.0`.
  NativeCore má 847 872 B a SHA
  `0B5CC15147819BC6F998FFCEE454943F51EEBCAFF0EEDC63ABA98794F5B02801`.

## Další krok

1. Vybrat další čisté managed rozhodovací/stavové jádlo podle aktivního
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
