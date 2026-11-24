## 17.114.0 - 24. 11. 2026, Dávka 111 (vydáno 17.113.0): GPU telemetry reducer nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 17:43:
  Source `17.114.0`, VerifiedRelease `17.113.0`, Installed `17.113.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Dávka 111 je hotová, změřeno, vydaná a nainstalovaná. Obsahový commit
  `fa16ce5`; strict brána `RELEASE_OK total=130,25s`. Instalátor SHA
  `9B0A3D12A7C582807189D820B3A77CB3E8EC258AEEA0DFECDDB8D5C27367E77A`;
  na desktopu je právě jeden Compact installer.
- Silent instalace přes UAC skončila exit 0. EXE i RuntimeHost
  `17.113.0.0`, HKLM `SpankyhoOptimizer` `17.113.0`. DLL
  `B1F9BCB239FF05F770278416AFC3B76215ABA13EE084D9712511E355B6DA751D`,
  829 440 B; zdrojová i nainstalovaná DLL mají stejný hash.
- CoreTests 116/116; QualityTests 43/43. První řádek tohoto souboru je po bumpu
  nastavený na `17.114.0`; Quality test ho čte, ne CHANGELOG.

### Co dávka 111 změnila

- Nový `native/Spanky.NativeCore/src/gpu_telemetry.rs` vybírá teplotu a zátěž
  GPU. ABI `0x000D4700`, crate `13.31.0`; snapshot 56 B.
- Priorita teploty `GPU Core` → `Hot Spot` → maximum; zátěž
  `GPU Core`/`Core`/`D3D 3D` → maximum. První vítěz, fallback jména GPU,
  rozsahy, embedded NUL, surrogáty a `Math.Round` ties-to-even zůstaly.
- `GpuTelemetrySelectionReducer` je native-first s funkčním managed fallbackem.
  Selhání native sample vyhodí výjimku, aby nevznikl částečný mix.
- Probe nad skutečným reducerem i FFI: 4 096 scénářů, 131 072 addů, 0 rozdílů;
  reálný pas 24 senzorů RTX 3060 Ti.
- Benchmark 2 326 ms managed vs 4 972 ms native; alokace 345 664 vs 528 064 B.
  Port je architekturní, žádné zrychlení se netvrdí.
- `cargo check`, `cargo clippy --all-targets -- -D warnings`, Release build,
  CoreTests 116/116, QualityTests 43/43 a strict release gate prošly. XAML,
  `MainWindow*`, hardwarové I/O a vzhled se neměnily.

### Další kroky

1. Vybrat dalšího čistého kandidáta z aktuálního managed povrchu; nejdřív
   charakterizovat skutečné vstupy a call path, ne předpokládat zisk.
2. Čtení přes proces bylo uzavřeno dávkou 107; zbývající nástroje jsou
   fallback, mutace nebo produkt. Debloater zůstává poslední.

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
