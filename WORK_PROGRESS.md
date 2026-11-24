## 17.112.0 - 24. 11. 2026, Dávka 109 (vydáno 17.111.0): CPU telemetry selection nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 16:06:
  Source `17.112.0`, VerifiedRelease `17.111.0`, Installed `17.111.0.0`.
  Jsou to tři různé skutečnosti; Source se nepoužívá jako důkaz instalace.
- Dávka 109 je hotová, změřeno, vydaná a nainstalovaná. Obsahový commit
  `c547c83`; strict brána `RELEASE_OK total=130,43s`. Instalátor SHA
  `966495593DE77D4AD6181D16D17030732DA4490104F8FD190016F27BA8018CD6`,
  49 304 534 B; na desktopu je právě jeden Compact installer.
- Silent instalace přes UAC skončila exit 0. EXE i RuntimeHost
  `17.111.0.0`, HKLM `SpankyhoOptimizer` `17.111.0`. DLL
  `C100D7B85CBA9A1AA1779B3557662CB8F3BC038D56D2AC6D74056135A5FDE24D`,
  822 784 B; zdrojová i nainstalovaná DLL mají stejný hash.
- CoreTests 116/116; QualityTests 43/43. Po automatickém bumpu Source je první
  řádek tohoto souboru nastavený na `17.112.0`; Quality test ho čte, ne CHANGELOG.

### Co dávka 109 změnila

- Nový `native/Spanky.NativeCore/src/cpu_telemetry.rs` obsahuje stateful
  selektor CPU teploty, teploty desky, zatížení, efektivního taktu a package
  power. ABI `0x000D4500`, crate `13.29.0`; snapshot má 104 B.
- `CpuTelemetrySelectionReducer` je native-first s funkčním managed fallbackem
  pro starší jádro. Selhání native sample se fail-closed nezveřejní jako
  částečný managed/native mix. `SafeHandle` deterministicky uvolní reducer.
- Zachována jsou pravidla priorit, první vítěz, maximum jen u fallback priority,
  absence hodnot, embedded NUL, osamocené surrogáty, český fallback text a
  `.NET Math.Round` ties-to-even. Texty snapshotu platí do dalšího `add`/`destroy`.
- `devtools/probe-cpu-telemetry-native.ps1`: 4 096 scénářů, 262 144 addů,
  82 senzorů v realistickém pasu, 0 rozdílů nad skutečným managed reducerem
  i produkční DLL.
- Benchmark 34 843 ms managed proti 93 223 ms native a 1 840 064 proti
  2 760 064 alokovaných B. Port je architekturní; žádné zrychlení se netvrdí.
- `rustfmt`, `cargo clippy -- -D warnings`, release build NativeCore, Release
  build aplikace/RuntimeHost/instaleru/test projektů a whitespace gate prošly.

### Další kroky

1. Další měřený kandidát: `AiProcessCpuEvidencePolicy`. Ještě je managed;
   nejdřív charakterizovat skutečné vstupy a porovnat obě implementace.
2. GPU telemetry reducer zůstává samostatným kandidátem.
3. Čtení přes proces bylo uzavřeno dávkou 107; zbývající nástroje jsou
   fallback, mutace nebo produkt. Debloater zůstává poslední.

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
