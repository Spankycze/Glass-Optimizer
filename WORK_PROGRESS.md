## 17.118.0 - 24. 11. 2026, Dávka 115 (vydáno a nainstalováno 17.117.0): observation politiky nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 19:38:
  Source `17.118.0`, VerifiedRelease `17.117.0`, Installed `17.117.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Obsahový commit `c05ff67`; strict brána `RELEASE_OK total=117,70s`.
  Instalátor SHA `8A49AACE182178190813F7A8380FCCADDCEA5F0808D50434A9EAA240DE9AA4B8`.
- `--silent-install` přes UAC doběhl exit 0. EXE, RuntimeHost i Core jsou
  `17.117.0.0`, HKLM `SpankyhoOptimizer` `17.117.0`; na desktopu je jeden Compact.
- Zdrojová i nainstalovaná NativeCore DLL mají SHA
  `7D04CD4C5F8D9EB0A5904AEE2416ACF9A51B6718CE0A16635F64EB6AED608A9E`,
  843 264 B.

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
- Debug build, `cargo clippy --lib -- -D warnings`, CoreTests 116/116,
  QualityTests 43/43 a strict release gate prošly. XAML a `MainWindow*` se neměnily.

### Další kroky

1. Vytvořit record commit dávky 115 a uložit trvalé poučení do project paměti.
2. Pokračovat inventárou dalšího čistého managed jádra bez I/O a bez nového UI.
3. DNS a bufferbloat zůstávají mimo cyklus; Debloater zůstává poslední.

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
