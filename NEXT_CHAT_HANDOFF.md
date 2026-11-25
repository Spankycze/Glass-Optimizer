# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 19:35 +01:
  Source `17.145.0`, VerifiedRelease `17.144.0`, Installed `17.144.0.0`.
- Na ploše je jeden Compact installer; SHA
  `BB56E3172CC0C6E3E39F40619736C73F2E71CA97CD48121CE0BED0D6DB87C093`.
- Content commit cleanupu je `1004c7a`; aktuální aktualizace uzavírá release record.

## Co je hotovo

- Rozsáhlý cleanup odstranil mrtvé Apps/Winhance UI, wrappery, helper typy,
  prázdné CLI smokes a izolovaný NativeBootstrap prototype. Živé funkce,
  fallbacky, bin/obj, UI a cizí práce zůstaly zachované.
- Duplicitní katalogové definice jsou konsolidované bez změny UI skupin;
  audit má `241` literálů a `169` registry targets bez duplikátů.
- Tři fail-closed opravy pokrývají externí obnovu, persistence recovery stavu
  a chybu task inventáře.
- NativeCore crate `13.60.0`, ABI `0x000D6400`; `14` mrtvých exportů pryč.
  Inventura `467/467`, žádné nevolané P/Invoke ani bridge wrappery.
- Strict gate `17.144.0` skončil `RELEASE_OK` za `146,33 s`. SHA-ověřená Compact
  instalace skončila kódem `0`; EXE/Core/RuntimeHost mají `17.144.0.0`, HKLM
  `17.144.0`. NativeCore SHA
  `A84CAA0129758582DCB307F323F3683A1FAA05411D2BF02FB36C468261A0F225`
  sedí se zdrojem a runtime ABI je `0x000D6400`.
- Forced build, startup/section smokes, Rust check/Clippy/rustfmt,
  CoreTests `116/116` a QualityTests `43/43` prošly.

## Další krok

1. Po kontrole diffu a indexů vytvořit scoped record commit pro nasazenou 17.144.0.
2. Navázat další měřenou dávkou ze Source `17.145.0`; před jakýmkoli dalším
   statusem nebo release znovu použít live gate a nejčerstvější handoff.

## Známé neblokující odchylky

- API compatibility gate hlásí `54` předchozí unreviewed removals od baseline
  `1a6dd2a`. V práci proti HEAD se nemění žádné veřejné deklarace těchto typů;
  baseline ani gate nebyly přepisovány. Tato kontrola není součástí strict gate.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML a vzhled neměnit. Žádné diagnostické panely, nové metriky ani
  duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
