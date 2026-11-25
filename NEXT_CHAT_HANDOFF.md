# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 18:00 +01:
  Source `17.144.0`, VerifiedRelease `17.143.0`, Installed `17.143.0.0`.
- Dávka 17.143.0 je vydaná a nasazená; content commit `9689b0d`, strict gate
  i SHA-ověřená instalace s read-back EXE/RuntimeHost/Core/HKLM/NativeCore prošly.

## Co je hotovo

- Bluetooth čte přes stávající class-filtered NativeCore export, ne přes celou
  PnP inventuru. Parity `1/1`; A/B `233,37 → 5,23 ms` (`44,58×`).
- Nový USB/HID candidate export za ABI `0x000D6300`, crate `13.59.0`, má parity
  `61/61` a A/B `233,13 → 157,49 ms` (`1,48×`). Finální managed filtr zůstává;
  selhání enumerace je `-1`, platný prázdný výsledek je prázdný snapshot.
- Source-generated cache kodek čte i staré JSON. Studená GPU inicializace
  `56,64 → 6,53 ms`, devices `6,24 → 4,29 ms`; teplé čtení není tvrzeno rychlejší.
- Forced build, startup/section smokes, runtime ABI/export audit, wrapper parity,
  CoreTests `116/116` a QualityTests `43/43` prošly. UI a Windows se neměnily.
- NativeCore DLL: 893 440 B, SHA
  `CA3A7AB1FF9945798F99AE8E2DB6C89561CC8862708DD65F3A3AC021FB64C066`.

## Další krok

1. Dokončit record commit pro vydanou a nasazenou 17.143.0; build metadata
   nezačlenit do content commitu.
2. Podle nového zadání auditovat mrtvý, duplikovaný a zastaralý kód read-only.
   Cizí nebo nedokončenou práci nemazat; odstranění musí mít důkaz nepoužití.
3. Skutečné vady opravovat nejmenšími kompletními změnami. Po změně Rust zdrojů
   používat `build-test.ps1 -Force`; před vydáním znovu strict release gate.
   Debloater až nakonec; DNS a bufferblot mimo cyklus.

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
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
