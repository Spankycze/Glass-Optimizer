## 17.117.0 - 24. 11. 2026, Dávka 115 (připraveno k strict release): observation politiky nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 19:28:
  Source `17.117.0`, VerifiedRelease `17.116.0`, Installed `17.116.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Poslední vydaná a nainstalovaná verze je `17.116.0`; installer SHA
  `C87A06FCE89AF89D6C26A48E60F7ACDC7943E32B2B16C76265F1B148C2C9B9B1`.
- Dávka 115 je implementovaná a ověřená lokálně; strict release, instalace,
  live gate a record commit ještě nebyly provedeny.

### Co dávka 115 změnila

- Nový `native/Spanky.NativeCore/src/observation_policies.rs` přebírá sedm
  časových/politických rozhodnutí a čtyři Overview redukce. ABI `0x000D4B00`,
  crate `13.35.0`; jde o 11 jmenných scalar/pointer exportů.
- Native-first wiring je v `AiWorkingSetSamplingPolicy`,
  `MemorySnapshotCachePolicy`, `ThemesCacheLifetimePolicy`,
  `AiSystemSmoothnessGuardService` a `OverviewTemperatureReadingPolicy`.
  Původní managed implementace zůstávají funkčními fallbacky.
- Zachována je přesná .NET semantika: default/rollback, hranice 8/20/16 s,
  `DateTimeKind.Utc`, teplotní tolerance `+2 s`/`-2 s`, `NaN`/nekonečno,
  první platná CPU teplota, RPM `1..6000` a ties-to-even.
- Probe nad zdrojovou DLL: 4 096 scénářů, 49 183 porovnání, 0 rozdílů;
  31 boundary, 9 raw guards, 3 fallbacky. FFI hlídá null, alignment, capacity
  a překrytí bufferů; panic nepřekročí C ABI.
- Benchmark 50 000 realistických cyklů: 25,812 ms managed vs 31,252 ms native
  (1,21× pomalejší), obě cesty 40 B. Port je architekturní, ne rychlostní.
- Debug build, `cargo clippy --lib -- -D warnings`, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML a `MainWindow*` se neměnily.

### Další kroky

1. Zkontrolovat finální diff a vytvořit scopový content commit dávky 115.
2. Spustit strict `build-release.ps1` pod `pwsh` 7; ověřit `RELEASE_OK`,
   testy, SHA instalátoru a bump Source `17.117.0 → 17.118.0`.
3. Nainstalovat SHA-ověřený Compact `--silent-install` přes UAC a ověřit
   EXE/RuntimeHost/Core/DLL/HKLM; potom live gate, heading a record commit.
4. Pokračovat další inventárou čistého managed jádra. DNS a bufferbloat zůstávají
   mimo cyklus; Debloater zůstává poslední.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` guard skriptu. Živý power plán nedlábit.
- Žádné živé změny NIC, DNS, registry, driverů, služeb ani browser profilů;
  žádný RAM cleanup. Nainstalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na fixních 9 zdrojích a 116 testech (24 v bráně + 92
  cíleně), QualityTests 43. Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
