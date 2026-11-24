## 17.121.0 - 24. 11. 2026, Dávka 118 (vydáno a nainstalováno): AiAdaptiveProcessScanPolicy nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 20:03 UTC:
  Source `17.121.0`, VerifiedRelease `17.120.0`, Installed `17.120.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Content commit `62a2ea2`; record commit je tento záznam. Na desktopu je jeden Compact.
- Strict gate vrátil `RELEASE_OK` za 130,27 s; installer SHA
  `839603C077122F15E7A641606C8BD791E2670AF265946BDF6942786BC1BFDC51`.
- EXE/RuntimeHost/Core jsou `17.120.0.0`, HKLM `17.120.0`, installer exit `0`.
- NativeCore ABI `0x000D4E00`, crate `13.38.0`, DLL 846 336 B a SHA
  `D24E6C7EFC3DA8E110C22C2BA4AE7DAE5FCF8B7161B86399005A2C0743E309D0`.

### Co dávka 118 změnila

- Nový `native/Spanky.NativeCore/src/ai_adaptive_process_scan.rs` přebírá pět
  čistých rozhodnutí `AiAdaptiveProcessScanPolicy`: interval skenu, monotonic
  CPU window seconds/comparability, shodu foreground HWND/PID a reuse snapshotu.
- Rust používá pouze scalar C ABI bez pointerů a bez `unsafe`; každý export má
  `catch_unwind`. Neplatné raw flagy a `DateTime` tick rozsahy vrací `-1`.
- C# zůstává native-first s kompletním managed fallbackem. Veřejná interna API
  ani call sites v `AdaptivePowerRuntimeService` se neměnily.
- Zachovány jsou 2/3/4/5/15s kadenci, `NaN`/infinity fast path, nulový baseline,
  přesné dvojité převody timestampů, hranice `<=60s`, `<interval`, stejné HWND/PID
  a okamžité odmítnutí smíšeného foreground snapshotu.

### Ověření

- Differential probe: 4 096 scénářů, 26 355 porovnání, 0 rozdílů;
  1 779 hraničních vstupů, 9 raw guardů, 3 fallback cesty.
- Benchmark: 19,023 ms managed vs 30,866 ms native (1,62× pomalejší),
  obě cesty 40 B. Port je architektonický; žádné zrychlení se netvrdí.
- `cargo check`, Clippy `--all-targets -- -D warnings`, strict native build,
  `build-fast.ps1`, CoreTests 116/116 a QualityTests 43/43 prošly.
- XAML a `MainWindow*` se neměnily; hardwarové I/O ani nastavení Windows nebyly dotčeny.
- Instalace: SHA instalátoru i nainstalované binárky souhlasí; `ui-state.json`,
  chybějící `user-feature-profile.json` a motiv `Dark` zůstaly beze změny.
  `HardwareCache` se očekávaně obnovila: jde o generované obálky `savedUtc`/fingerprint,
  nikoli o uživatelská nastavení.

### Další kroky

1. Pokračovat dalším čistým managed jádrem bez I/O; Debloater zůstává poslední.
   DNS a bufferbloat zůstávají mimo cyklus.
2. Před dalším releasem znovu spustit live gate a ověřit dirty sadu i installer SHA.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v guard skriptu. Živý power plán nedlábit.
- Žádné živé změny NIC, DNS, registry, driverů, služeb ani browser profilů;
  žádný RAM cleanup. Nainstalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
