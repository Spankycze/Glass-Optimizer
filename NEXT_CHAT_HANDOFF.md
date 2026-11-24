# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 21:51 +01:
  Source `17.123.0`, VerifiedRelease `17.122.0`, Installed `17.122.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 120 je vydaná a nasazená jako `17.122.0`; content commit `ba58c91`.
  Na desktopu je jeden Compact, SHA
  `4D9AACEE900BC7098996F54B4389F3BD5B429C8AAC2CD092AC626A5A5BABB22C`.
- Strict checkpoint: `outcome=OK`, built `17.122.0`, source `17.123.0`.
- Instalace potvrzuji EXE/RuntimeHost/Core `FileVersion 17.122.0.0`,
  ProductVersion `17.122.0+ba58c91c27bbd30460d7e92481c638d82863b03f`,
  HKLM `17.122.0` a transakční log. Helper nezachycil exit evidence; exit kód
  se netvrdí a instalátor se znovu nespouštěl.
- NativeCore má 847 360 B a SHA
  `72A40BC3D958FFB5F27F86C4026191D64C9A93AFB7F6F889E6DB413E7979FDE5`.
- UI stav, chybějící profil funkcí a motiv `Dark` zůstaly beze změny.
  HardwareCache je generovaný stav, ne uživatelské nastavení; samostatné hashe UI
  jsou platné, ale agregátní A/B cache nebyl metodicky sjednocený.
- První řádek WORK_PROGRESS je `17.123.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 120 udělala

- `tweak_dependency_rules.rs` přenesla čisté rozhodování RSS, VBS/HVCI a hypervisoru
  do Rustu. ABI `0x000D5000`, crate `13.40.0`, scalar `u16 -> i32`.
- Rust ověřuje deset bitů i `Pending` bez přítomnosti a vrací `-1` pro fallback.
- C# `Evaluate` zůstává lazy a native-first; managed fallback, pořadí a texty jsou zachovány.
- Probe: 486 scénářů, 498 porovnání, 0 rozdílů; 13 boundary, pět raw guardů,
  tři fallbacky. Benchmark 1,05× pomalejší; žádné zrychlení se netvrdí.
- Rust check/Clippy/build, build-fast, CoreTests 116/116, QualityTests 43/43
  a strict release prošly. XAML, `MainWindow*`, I/O a vzhled se neměnily.

## Další krok

1. Pokračovat dalším čistým managed jádrem bez I/O; Debloater zůstává poslední.
   DNS a bufferblot zůstávají mimo cyklus. Před dalším releasem spustit live gate.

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
