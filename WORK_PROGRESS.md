## 17.113.0 - 24. 11. 2026, Dávka 111: GPU telemetry reducer nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 17:34:
  Source `17.113.0`, VerifiedRelease `17.112.0`, Installed `17.112.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Dávka 111 je implementovaná a připravená k strict release. Obsahový commit
  zatím nevznikl; nová zdrojová DLL má SHA
  `A07C47A2AC98A54660BA1060DE4FEFCA02B460D9B8AAD306C504E3273930F5D4`,
  829 440 B.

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
- `cargo check`, `cargo clippy --all-targets -- -D warnings`, Release build
  aplikace, CoreTests 116/116 a QualityTests 43/43 prošly. XAML, `MainWindow*`,
  hardwarové I/O a vzhled se neměnily.

### Další kroky

1. Scopový content commit včetně DLL; strict release `17.113.0` pod `pwsh` 7.
2. SHA-ověřený Compact `--silent-install` přes UAC, kontrola EXE/HOST/DLL/HKLM.
3. Po bumpu Source na `17.114.0` opravit heading, handoff a RESUME; 116 + 43;
   record commit. Debloater zůstává poslední.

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
