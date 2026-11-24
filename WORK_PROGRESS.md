## 17.116.0 - 24. 11. 2026, Dávka 113 (vydáno 17.115.0): minutové agregace procesů nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 18:42:
  Source `17.116.0`, VerifiedRelease `17.115.0`, Installed `17.115.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Dávka 113 je hotová, změřena, vydaná a nainstalovaná. Obsahový commit
  `b1d9e30`; strict brána `RELEASE_OK total=110,52s`. Instalátor SHA
  `2D9884EB57D54EC495D89E5C25C6B6471BCDCD63D15A27A017DE9174C46940C4`;
  na desktopu je právě jeden Compact installer.
- Silent instalace přes UAC skončila exit 0. EXE i RuntimeHost
  `17.115.0+b1d9e30b634336afcc70dc41c59a2c448c5d7357`, HKLM
  `SpankyhoOptimizer` `17.115.0`. DLL
  `200994055D6024C739E1ACDC7B6EEFC36C17EA6550F7D9A693E5F781CB0047AF`,
  833 536 B; zdrojová i nainstalovaná DLL mají stejný hash.
- CoreTests 116/116; QualityTests 43/43. První řádek tohoto souboru je po bumpu
  nastavený na `17.116.0`; Quality test ho čte, ne CHANGELOG.

### Co dávka 113 změnila

- Nový `native/Spanky.NativeCore/src/adaptive_process_sample_metric_window.rs`
  drží kompletní `AdaptiveProcessSampleMetricWindow`. ABI `0x000D4900`, crate
  `13.33.0`, snapshot 152 B, explicitní handle lifetime a `catch_unwind`.
- `.NET` činnost zůstala jako funkční fallback: `Add`, `Read`, `TakeAndReset`,
  dispose a oba smoky. Runtime selhání resetuje native okno; aktuální add se
  znovu zpracuje managed cestou. Zavřený SafeHandle je bezpečně odchycen.
- Zachovány první vzorek, invalid vstupy bez změny stavu, unchecked sumy, IEEE
  aritmetika a signed-zero `Math.Min`/`Math.Max`. XAML a `MainWindow*` se neměnily.
- Probe nad skutečnou službou i FFI: 4 096 scénářů, 293 020 addů, 55 425 čtení,
  0 rozdílů; 19 invalid vstupů, 90 hraničních kombinací, 4 null guards, 3 fallbacky.
  Stejná sonda nad nainstalovanou DLL opět vrátila 0 rozdílů a ABI `0x000D4900`.
- Benchmark 2,682 ms managed vs 6,274 ms native; obě cesty 0 B. Port je
  architekturní, native FFI je přibližně 2,34× pomalejší; žádné zrychlení se netvrdí.
- `cargo check`, `cargo clippy --all-targets -- -D warnings`, Release build,
  CoreTests 116/116, QualityTests 43/43 a strict release gate prošly.
- Release evidence dávky 112 bylo opraveno strojově čitelným SHA v `RESUME.md`;
  svěží live gate potvrdil `VERIFIED_CHECKPOINT_DESKTOP_HASH`.

### Další kroky

1. Vytvořit record commit dávky 113 a uložit trvalé poučení do project paměti.
2. Vybrat další čisté managed jádro bez I/O a bez nového UI; nejprve inventura
   a parity contract, potom samostatná ABI, differential probe a měření.
3. DNS a bufferbloat zůstávají kvůli síťové orchestraci mimo tenhle cyklus.
   Čtení přes proces uzavřela dávka 107; Debloater zůstává poslední.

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
