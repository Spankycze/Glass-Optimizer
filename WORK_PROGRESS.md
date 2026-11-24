## 17.122.0 - 24. 11. 2026, Dávka 119 uzavřena: Fan watchdog a AI service-start policy nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 21:25 +01:
  Source `17.122.0`, VerifiedRelease `17.121.0`, Installed `17.121.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Content commit `ed6cb96`; strict release `17.121.0` má `RELEASE_OK`.
  Record commit je tento záznam. Na desktopu je jeden Compact.
- Installer SHA
  `46003E6641EC4E3135347204FEA31499BBC40284196C63CEE5F0AA7169B571DA`.
- Instalace `INSTALL_PASS`: exit `0`, EXE/RuntimeHost/Core `FileVersion 17.121.0.0`,
  `ProductVersion 17.121.0+ed6cb963a1788b82144784453c574b47c1930fae`, HKLM `17.121.0`.
- Nainstalovaná NativeCore má 846 848 B a SHA
  `9DB5FA62F7BE30B5100D38C7B8107AB60504C4E3FF4EE53D3D51AF0A3BD11AE4`.
- `ui-state.json`, chybějící `user-feature-profile.json`, motiv `Dark` i generovaný
  `HardwareCache` zůstaly před/po instalaci beze změny.

### Co dávka 119 mění

- Nový `native/Spanky.NativeCore/src/fan_watchdog_service_start.rs` přebírá sedm
  čistých rozhodnutí `FanWatchdogLoopPolicy` a `AiMaintenanceServiceStartPolicy`:
  restart agenta, periodicitu, shodu process-start timestampu, freshness heartbeatu,
  normalizaci SCM start režimu, držení vlastníka a reason code blokace.
- ABI `0x000D4F00`, crate `13.39.0`; scalar C ABI bez pointerů a bez `unsafe`.
  Každý export používá `catch_unwind`; neplatná raw data vrací `-1` pro fallback.
- Tick odčty používají `i128`, `DateTime` rozsah je kontrolovaný a tolerance `+2 s`
  zůstává přesná. Přetékající .NET `AddSeconds(2)` na horní hranici neskončí jako
  rozdíl: native vrátí `-1` a použije se původní managed výraz.
- C# zůstává native-first s kompletním managed fallbackem; veřejná API a call sites
  se neměnily. XAML, `MainWindow*`, hardwarové I/O a vzhled zůstávají beze změny.

### Ověření

- Differential probe: 4 096 scénářů, 28 982 porovnání, 0 rozdílů;
  312 hraničních vstupů, 17 raw guardů, tři fallback cesty.
- Benchmark: 2,833 ms managed vs 4,929 ms native (1,74× pomalejší),
  obě cesty 0 B. Port je architektonický; žádné zrychlení se netvrdí.
- `rustfmt`, `cargo check`, Clippy `--all-targets -- -D warnings`, strict native build,
  `build-fast.ps1`, CoreTests 116/116 a QualityTests 43/43 prošly.

### Další kroky

1. Pokračovat dalším čistým managed jádrem bez I/O; Debloater zůstává poslední.
   DNS a bufferblot zůstávají mimo cyklus.
2. Před dalším releasem znovu spustit live gate a ověřit dirty sadu i installer SHA.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v guard skriptu. Živý power plán nedlábit.
- Žádné živé změny NIC, DNS, registry, driverů, služeb ani browser profilů;
  žádný RAM cleanup. Nainstalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
