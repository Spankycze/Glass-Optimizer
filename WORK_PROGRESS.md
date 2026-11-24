## 17.111.0 - 24. 11. 2026, Dávka 108 (vydáno 17.110.0): fan aritmetika nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 14:55:
  Source `17.111.0`, VerifiedRelease `17.110.0`, Installed `17.110.0.0`.
  Jsou to tři různé skutečnosti; Source se nepoužívá jako důkaz instalace.
- Dávka 108 je hotová, změřeno, vydaná a nainstalovaná. Obsahový commit
  `2140861`; strict brána `RELEASE_OK total=127,78s`. Instalátor SHA
  `B393A58DBA3486D90812D81D29FAE3382B8D0A66BF4C0D87EE0E836DB63FD34E`,
  49 296 342 B; na desktopu je právě jeden Compact installer.
- Silent instalace přes UAC skončila exit 0. EXE i RuntimeHost
  `17.110.0.0`, HKLM `SpankyhoOptimizer` `17.110.0`. DLL
  `5C259B3F4C65808B312DAFDC2C5F0E2CE61D240D19169FC4003E79FA506286D8`,
  813 056 B. CoreTests 116/116; QualityTests 43/43 po opravě headingu.

### Co dávka 108 změnila

- Nový `native/Spanky.NativeCore/src/fan_curve.rs` obsahuje interpolaci
  čtyřbodové křivky a AUTO65 výpočet cílového RPM. ABI `0x000D4400`, crate
  `13.28.0`. WinUI vzhled, XAML a hardwarové I/O zůstávají beze změny.
- `FanProfileService` je native-first; managed tělo zůstalo funkčním
  fallbackem pro starší jádro. `RustNativeCore` hlídá spodní ABI mez a chybějící
  export neodebere dostupnost ostatních funkcí.
- Parita `devtools/probe-fan-curve-native.ps1`: 65 536 normalizovaných křivek
  + 6 080 teplotních/trendových stavů, 0 rozdílů. Zahrnuty `NaN`, ±infinity,
  hranice bodů i segmentů, clampy a AUTO65 prahy.
- Stávající smoke `RunFanCurveAllocationSmoke`: 4 096/4 096 shod,
  16 384 kol, `baselineB=917504 optimizedB=0`, žádné HID zápisy.
- `cargo fast-check`, `cargo clippy --all-targets -- -D warnings`, rustfmt,
  C# Debug build i `git -c core.whitespace=cr-at-eol diff --check` prošly.
- Mikrobenchmark native cestu neprokazuje jako rychlejší: 200 000 volání
  4,347 ms managed vs 6,252 ms native. Port je architekturní; žádné
  zrychlení se netvrdí. Produkce volá jen pár kanálů za tick.

### Další kroky

1. Record commit `17.110.0` uzavírá toto vydání a obnovený handoff.
2. Následující měřený kandidát: CPU telemetry selection reducer; nejdřív
   ověřit skutečné vstupy a obě implementace, ne předpokládat zisk.
3. Čtení přes proces bylo uzavřeno dávkou 107. Zbývající nástroje jsou
   fallback, mutace nebo produkt; registry mutace zůstávají kvůli trvanlivému
   zápisu. Debloater zůstává poslední.

### Neměnit

- XAML a veškerý `MainWindow*` code-behind = vzhled; žádné UI redesign ani
  nové diagnostické bloky.
- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` guard skriptu. Živý power plán nedlábit.
- Žádné živé změny NIC, DNS, registry, driverů, služeb ani browser profilů;
  žádný RAM cleanup. Nainstalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na fixních 9 zdrojích a 116 testech (24 v bráně + 92
  cíleně), QualityTests 43. Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
- Po automatickém bumpu Source je nutné přepsat první řádek WORK_PROGRESS na
  nové `SpankyVersion`; Quality test čte právě ten řádek, ne CHANGELOG.
