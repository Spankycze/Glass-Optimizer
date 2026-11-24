## 17.113.0 - 24. 11. 2026, Dávka 110 (vydáno 17.112.0): process CPU evidence policy nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 17:04:
  Source `17.113.0`, VerifiedRelease `17.112.0`, Installed `17.112.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Dávka 110 je hotová, změřeno, vydaná a nainstalovaná. Obsahový commit
  `364874e`; strict brána `RELEASE_OK total=136,18s`. Instalátor SHA
  `0384B9686FD0439F8E5D9E9E312BF3A2F2C26EE9A156C451A04CC40B40B06530`;
  na desktopu je právě jeden Compact installer.
- Silent instalace přes UAC skončila exit 0. EXE i RuntimeHost
  `17.112.0.0`, HKLM `SpankyhoOptimizer` `17.112.0`. DLL
  `B5072239EB4B92933866016FE50762962D29556BFFF7759B360B6B76C16BA608`,
  824 832 B; zdrojová i nainstalovaná DLL mají stejný hash.
- CoreTests 116/116; QualityTests 43/43. Po automatickém bumpu Source je první
  řádek tohoto souboru nastavený na `17.113.0`; Quality test ho čte, ne CHANGELOG.

### Co dávka 110 změnila

- Nový `native/Spanky.NativeCore/src/ai_process_cpu.rs` obsahuje porovnatelnost
  CPU counter, reprezentativní pokrytí, pokrytí foregroundu a výpočet procent.
  ABI `0x000D4600`, crate `13.30.0`.
- `AiProcessCpuEvidencePolicy` je native-first s funkčním managed fallbackem.
  Platný native `false`/`null` zůstává verdiktem a nespouští fallback.
- Zachovány `TimeSpan` ticks, tolerance counteru, instances gate, nullable
  výsledek, clamp a `.NET Math.Round` ties-to-even.
- `devtools/probe-ai-process-cpu-evidence-native.ps1` srovnává skutečný
  managed policy i C# FFI: 5 860 counter, 7 624 coverage a 22 096 percent
  případů, 0 rozdílů; reálný snapshot 330 procesů, šest percentních callů.
- Benchmark 46 262 ms managed vs 73 877 ms native; alokace 64 vs 64 B.
  Port je architekturní, žádné zrychlení se netvrdí.
- `rustfmt`, `cargo clippy --all-targets -- -D warnings`, release build,
  CoreTests 116/116, QualityTests 43/43 a strict release gate prošly.

### Další kroky

1. GPU telemetry reducer zůstává samostatným měřeným kandidátem.
2. Čtení přes proces bylo uzavřeno dávkou 107; zbývající nástroje jsou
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
