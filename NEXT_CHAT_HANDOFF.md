# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:51 +01:
  Source `17.125.0`, VerifiedRelease `17.124.0`, Installed `17.124.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `1C96A11FB806EA5A7504396AAAEA2E994A3253BF737C8858AE7BC3E7E7E11DBD`.

## Co je hotovo

- Dávka 123 přenesla finální AI write-admission konjunkci do
  `ai_maintenance_boundary.rs`. ABI `0x000D5300`, crate `13.43.0`, jeden
  scalar export; freshness a workload resolution zůstaly na native cestách.
- C# je native-first s managed fallbackem. Live experiment lease a candidate
  revalidation zůstávají samostatnými branami.
- Probe: 26 080 porovnání, 0 rozdílů; 13 hraničních vstupů, 20 raw guardů,
  tři fallback cesty. Benchmark 4,42× pomalejší; žádné zrychlení se netvrdí.
- `rustfmt`, check/Clippy/native build, build-fast, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.
- NativeCore má 848 384 B a SHA
  `D1C435BFB5E2D151F92B2B4B7836A13CD734F3D36DB825A9D29C28047E5D24FA`.

## Další krok

1. Zkontrolovat aktuální dirty sadu a scoped diff; vytvořit content commit.
2. Spustit strict release `17.125.0`; rozhoduje `RELEASE_OK` a checkpoint.
3. Nainstalovat SHA-ověřený Compact `--silent-install` přes UAC, ověřit
   EXE/RuntimeHost/Core/NativeCore/HKLM a vytvořit record commit.
4. Až po uzavření pokračovat dalším čistým jádrem. Debloater až nakonec;
   DNS a bufferblot mimo cyklus.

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
