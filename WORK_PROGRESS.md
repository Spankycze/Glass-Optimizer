## 17.120.0 - 24. 11. 2026, Dávka 117 (vydáno a nainstalováno): AiDriverAutomationPolicy nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 20:36:
  Source `17.120.0`, VerifiedRelease `17.119.0`, Installed `17.119.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Dávka 117 je vydaná a nainstalovaná jako 17.119.0; content commit `9be39cc`,
  record commit je tento záznam. Na desktopu je jeden Compact installer.
- Strict gate `RELEASE_OK` za 127,88 s; installer SHA
  `6D0EF89549A02DA8729BE6753854401E85061DB82C07909A2F0EB5298A2991F0`.
- Poslední checkpoint je `kind=release`, built `17.119.0`, source `17.120.0`.
  Nainstalovaná NativeCore DLL má 845 312 B a SHA
  `54E733BCC5F985AB415DF6071D89D1671D20768CCC3C4E747A7C6D7A2171919F`.

### Co dávka 117 změnila

- Nový `native/Spanky.NativeCore/src/ai_driver_automation.rs` přebírá čisté
  bezpečnostní rozhodování `AiDriverAutomationPolicy`. ABI `0x000D4D00`,
  crate `13.37.0`, devět scalar C ABI exportů bez pointerů a bez `unsafe`.
- Rust rozhoduje o uvolnění držáku, vhodnosti start/type, observation freshness,
  živém SCM stavu, blokaci mutace, obnově připojeného zařízení, minimální
  observaci a reason code důvodu odmítnutí. Texty zůstávají v C#.
- C# je native-first s funkčním managed fallbackem. Zachované jsou fail-closed
  pořadí guardů, 24hodinové držení, zpětný timestamp, 10minutová observation
  hranice, `DateTimeKind.Utc`, clamp 30–60 minut a přesné texty důvodů.
- Každý C ABI vstup používá `catch_unwind`; neplatné raw flagy, `DateTimeKind`
  a tick rozsahy vrací `-1`, tedy fallback. Devět exportů existuje v DLL a všech
  devět má zapojené volající.

### Ověření

- Differential probe: 4 096 scénářů, 36 906 porovnání, 0 rozdílů;
  42 hraničních vstupů, 9 raw guardů, 3 fallback cesty.
- Benchmark: 30,895 ms managed vs 47,506 ms native (1,54× pomalejší),
  obě cesty 40 B. Port je architektonický; žádné zrychlení se netvrdí.
- `cargo check`, Clippy `--lib -- -D warnings`, native build, `build-fast.ps1`,
  CoreTests 116/116, QualityTests 43/43 a Release build Core/WinUI/RuntimeHost/
  installeru prošly. XAML a `MainWindow*` se neměnily.
- Strict `build-release.ps1` včetně 24 readonly Core a 43 Quality testů vrátil
  `RELEASE_OK`. Compact `--silent-install` skončil `EXIT=0`; EXE, RuntimeHost
  a Core jsou `17.119.0.0`, HKLM `17.119.0`, NativeCore SHA sedí s artefaktem.

### Další kroky

1. Vytvořit record commit s tímto stavem a aktualizovaným handoffem.
2. Pokračovat další čistou inventárou managed jádra bez I/O; Debloater poslední,
   DNS a bufferbloat mimo cyklus.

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
