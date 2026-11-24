## 17.110.0 - 24. 11. 2026, Dávka 108 (připraveno): fan aritmetika nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 14:48:
  Source `17.110.0`, VerifiedRelease `17.109.0`, Installed `17.109.0.0`.
  Jsou to tři různé skutečnosti; Source se nepoužívá jako důkaz instalace.
- Dávka 107 je uzavřená releasem 17.109.0 (`824ff45`, `0f50156`, record
  `fced5e0`). Brána `RELEASE_OK total=127,78s`; CoreTests 116/116,
  QualityTests 43/43. Instalátor SHA
  `9653F882138C148DEF4AEEC707D5E1D465A5D0CEA5FE8B6D3603A6C2BCAAE3A2`.
- Dávka 108 je implementovaná a cíleně ověřená, ale ještě neprošla strict
  release bránou ani instalací. Po gate se Source zvýší na `17.111.0`.

### Co dávka 108 změnila

- Nový `native/Spanky.NativeCore/src/fan_curve.rs` obsahuje interpolaci
  čtyřbodové křivky a AUTO65 výpočet cílového RPM. ABI `0x000D4400`, crate
  `13.28.0`; zdrojová DLL SHA
  `5C259B3F4C65808B312DAFDC2C5F0E2CE61D240D19169FC4003E79FA506286D8`,
  813 056 B. Není to ještě nainstalovaná DLL.
- `FanProfileService` je native-first, managed tělo zůstalo jako funkční
  fallback pro starší jádro. `RustNativeCore` hlídá spodní ABI mez a chybějící
  export neodebere dostupnost ostatních funkcí.
- Parita `devtools/probe-fan-curve-native.ps1`: 65 536 normalizovaných křivek
  + 6 080 teplotních/trendových stavů, 0 rozdílů. Zahrnuty `NaN`, ±infinity,
  hranice bodů i segmentů, clampy a AUTO65 prahy.
- Stávající smoke `RunFanCurveAllocationSmoke`: 4 096/4 096 shod,
  16 384 kol, `baselineB=917504 optimizedB=0`, žádné HID zápisy.
- `cargo fast-check`, `cargo clippy --all-targets -- -D warnings`, rustfmt,
  C# Debug build i `git -c core.whitespace=cr-at-eol diff --check` prošly.
- Mikrobenchmark native cestu neprokazuje jako rychlejší: 200 000 volání
  4,347 ms managed vs 6,252 ms native. Port je proto architekturní; žádné
  zrychlení se netvrdí. Produkce volá jen pár kanálů za tick.

### Další kroky

1. Scopový obsahový commit zdrojů, sondy a CHANGELOGU; build-generated
   `.ai-state`, `CURRENT_STATE.md` a `RESUME.md` do něj nezařazovat.
2. Strict `build-release.ps1` pod `pwsh` 7; log mimo `artifacts/`, protože je
   brána maže. Verdikt `RELEASE_OK`, ne jen exit roury.
3. Nainstalovat jediný SHA-ověřený Compact installer `--silent-install` přes
   běžné UAC; zkontrolovat exit, EXE, RuntimeHost, HKLM a DLL.
4. `get-live-project-state.ps1 -AsJson`, WORK_PROGRESS řádek 1 na nové Source,
   QualityTests 43/43, krátký record commit a obnova handoffu.
5. Následující měřený kandidát: CPU telemetry selection reducer. Debloater
   zůstává poslední.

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
- Čtení přes proces bylo uzavřeno dávkou 107; zbývající nástroje jsou fallback,
  mutace nebo produkt. Registry mutace zůstávají kvůli trvanlivému zápisu.
