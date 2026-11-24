## 17.115.0 - 24. 11. 2026, Dávka 112 (vydáno 17.114.0): workload forecast nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 18:16:
  Source `17.115.0`, VerifiedRelease `17.114.0`, Installed `17.114.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Dávka 112 je hotová, změřena, vydaná a nainstalovaná. Obsahový commit
  `1f94f1c`; strict brána `RELEASE_OK total=124,72s`. Instalátor SHA
  `18D67FCDC65ECFACA54CA2836BC196F4A5FFF71E55A2E6E7E1C7648EA12DCBB4`;
  na desktopu je právě jeden Compact installer.
- Silent instalace přes UAC skončila exit 0. EXE i RuntimeHost
  `17.114.0+1f94f1c0924409b17048e8ef8c69987c9eb16cfb`, HKLM
  `SpankyhoOptimizer` `17.114.0`. DLL
  `B6F67944DB7149BAD0F47ACCC8E40BECBE44982EEC35B9C8EE861FC2E5712C2B`,
  831 488 B; zdrojová i nainstalovaná DLL mají stejný hash.
- CoreTests 116/116; QualityTests 43/43. První řádek tohoto souboru je po bumpu
  nastavený na `17.115.0`; Quality test ho čte, ne CHANGELOG.

### Co dávka 112 změnila

- Nový `native/Spanky.NativeCore/src/ai_workload_forecast.rs` drží 168 hodinových
  bucketů, EMA a statistiky aktivity. ABI `0x000D4800`, crate `13.32.0`.
- Zachovány první vzorek, `Alpha = 0.05`, minimálně 30 vzorků, práh 0,70,
  standard error a saturace `int.MaxValue`; perzistence JSON zůstala beze změny.
- `AiWorkloadForecastService` je native-first s funkčním managed fallbackem.
  Runtime selhání nejprve převede snapshot a až potom přepne model.
- Probe nad skutečnou službou i FFI: 4 096 scénářů, 330 108 addů i dotazů,
  0 rozdílů; osm chybných modelů, invalid native inputs, oba smokes, byte shoda
  persisted JSON.
- Benchmark 5 076 ms managed vs 6 907 ms native; obě cesty 0 B v měřeném cyklu.
  Port je architekturní, žádné zrychlení se netvrdí.
- `cargo check`, `cargo clippy --all-targets -- -D warnings`, Release build,
  CoreTests 116/116, QualityTests 43/43 a strict release gate prošly. XAML,
  `MainWindow*`, hardwarové I/O a vzhled se neměnily.

### Další kroky

1. Přenést čistý `AdaptiveProcessSampleMetricWindow` za samostatnou ABI;
   nejprve charakterizovat sumy, invalid vstupy, snapshot a `TakeAndReset`.
2. DNS a bufferbloat zůstávají kvůli síťové orchestráci mimo tenhle cyklus.
   Čtení přes proces bylo uzavřeno dávkou 107; Debloater zůstává poslední.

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
