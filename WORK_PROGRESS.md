## 17.118.0 - 24. 11. 2026, Dávka 116 (připraveno k strict release): AiWorkloadStabilizer nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 19:59:
  Source `17.118.0`, VerifiedRelease `17.117.0`, Installed `17.117.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Zdrojová NativeCore DLL má SHA
  `05BAEC8971D407949C1F51BA7498D65551A614095FE6DBCFF7B6DEA284DA4E9F`,
  844 288 B. Není to zatím důkaz o nainstalované knihovně.

### Co dávka 116 změnila

- Nový `native/Spanky.NativeCore/src/ai_workload_stabilizer.rs` přebírá
  rozhodovací jádro `AiWorkloadStabilizer`. ABI `0x000D4C00`, crate `13.36.0`,
  explicitní handle a 24bajtový snapshot.
- `AiWorkloadStabilizer.cs` je native-first; původní managed logika zůstává
  funkčním fallbackem. Po každém úspěšném native kroku se zrcadlí `Stable`,
  `Candidate`, `Votes` i poslední CPU timestamp, aby fallback pokračoval
  z posledního známého stavu.
- Zachována je hysterese: okamžitý `Game`, dva hlasy pro odchod i
  `Background`/`Interactive`, tři pro `Idle`; duplicitní/starší timestamp
  nehlasuje a zpětný skok alespoň o minutu evidence resetuje.
- Probe: 2 048 scénářů × 96 kroků, 376 731 porovnání,
  786 508 kontrolovaných stavových polí, 0 rozdílů; 16 boundary, 12 raw guards,
  3 fallbacky. Stejná parita prošla i nad produkční release DLL.
- Benchmark release DLL: 6,393 ms managed vs 11,600 ms native
  (1,81× pomalejší), obě cesty 0 B. Port je architekturní, ne rychlostní.
- `cargo check`, Clippy `--lib -- -D warnings`, native build, Debug build,
  CoreTests 116/116 a QualityTests 43/43 prošly. XAML a `MainWindow*` se neměnily.

### Další kroky

1. Vytvořit scopový obsahový commit dávky 116.
2. Spustit strict `build-release.ps1` pod `pwsh` 7 a ověřit `RELEASE_OK`
   i `.ai-state/LAST_RELEASE_CHECKPOINT.json`; logovat mimo `artifacts/`.
3. Nainstalovat SHA-ověřený Compact `--silent-install` přes běžné UAC,
   ověřit EXE/RuntimeHost/Core/DLL/HKLM a vytvořit record commit po bumpu.
4. Pokračovat další inventárou čistého managed jádra bez I/O a bez nového UI.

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
- DNS a bufferbloat zůstávají mimo cyklus; Debloater zůstává poslední.
