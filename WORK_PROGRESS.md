## 17.122.0 - 24. 11. 2026, Dávka 120: Tweak dependency rules nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 21:35 +01:
  Source `17.122.0`, VerifiedRelease `17.121.0`, Installed `17.121.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 119 je vydaná a nainstalovaná jako `17.121.0`. Na desktopu je jeden Compact,
  SHA `46003E6641EC4E3135347204FEA31499BBC40284196C63CEE5F0AA7169B571DA`.
- Dávka 120 je připravená ve zdrojích, ještě bez content commitu a bez vydání.
  Před releasem je nutné dokončit build-fast, cílené testy a strict gate.

### Co dávka 120 mění

- `native/Spanky.NativeCore/src/tweak_dependency_rules.rs` přebírá čisté rozhodnutí
  `TweakDependencyRulesService`: shodu cílového stavu RSS, konflikt VBS/HVCI,
  varování před chybějícím HVCI a rozdílný cílový stav hypervisoru/VBS.
- ABI `0x000D5000`, crate `13.40.0`; scalar `u16 -> i32` bez pointerů a bez `unsafe`.
  Rust ověřuje všech deset bitů a `Pending` bez přítomnosti; neplatný stav vrací `-1`.
- C# `Evaluate` zůstává lazy a native-first. Zachován je kompletní managed fallback,
  pořadí i přesné texty všech `TweakPreflightIssue`.
- Veřejné API, XAML, `MainWindow*`, hardwarové I/O, vzhled a nastavení Windows se neměnily.

### Ověření

- Differential probe: 486 scénářů, 498 porovnání, 0 rozdílů; 13 boundary,
  pět raw guardů, tři fallback cesty. Zahrnuto `Ordinal` i `OrdinalIgnoreCase`.
- Benchmark: 38,874 ms managed vs 40,889 ms native (1,05× pomalejší);
  280 B vs 320 B na evaluaci. Port je architektonický, žádné zrychlení se netvrdí.
- `rustfmt`, `cargo check`, Clippy `--all-targets -- -D warnings`, strict native build,
  `build-fast.ps1`, CoreTests 116/116 a QualityTests 43/43 prošly.
  DLL má 827,5 KB a SHA
  `72A40BC3D958FFB5F27F86C4026191D64C9A93AFB7F6F889E6DB413E7979FDE5`.
- Ještě čeká content commit, strict release, instalace a record commit.

### Další kroky

1. Dokončit cílené testy, scopovaný content commit a strict release `17.122.0`.
2. Nainstalovat SHA-ověřený Compact přes UAC, ověřit EXE/RuntimeHost/Core/NativeCore,
   HKLM a zachování uživatelských nastavení. Vytvořit record commit a čistý tree.
3. Po uzavření pokračovat dalším čistým managed jádrem; Debloater zůstává poslední.
   DNS a bufferblot zůstávají mimo cyklus.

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
