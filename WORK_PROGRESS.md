## 17.121.0 - 24. 11. 2026, Dávka 119 (příprava vydání): Fan watchdog a AI service-start policy nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 21:13 +01:
  Source `17.121.0`, VerifiedRelease `17.120.0`, Installed `17.120.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Poslední ověřený installer SHA
  `839603C077122F15E7A641606C8BD791E2670AF265946BDF6942786BC1BFDC51`.
- Content commit pro dávku 119 ještě nevznikl; strict release ani instalace neproběhly.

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

1. Vytvořit scopovaný content commit se zdroji, DLL, CHANGELOGEM a probe.
2. Spustit strict `build-release.ps1`, ověřit `RELEASE_OK` a checkpoint.
3. Nainstalovat SHA-ověřený Compact přes `--silent-install`, ověřit binárky,
   HKLM a uživatelská nastavení; potom doplnit record commit a live gate.
4. Po uzavření pokračovat dalším čistým managed jádrem; Debloater zůstává poslední.
   DNS a bufferblot zůstávají mimo cyklus.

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
