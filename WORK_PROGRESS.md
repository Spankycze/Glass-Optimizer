## 17.116.0 - 24. 11. 2026, Dávka 114 (připraveno k vydání): top-30 procesů nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 18:59:
  Source `17.116.0`, VerifiedRelease `17.115.0`, Installed `17.115.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Dávka 113 je uzavřená record commitem `41e4be6`; vydaná a nainstalovaná verze
  `17.115.0` zůstává posledním ověřeným releasem.
- Dávka 114 je implementovaná a ověřená, ale ještě nevydaná a nenainstalovaná.

### Co dávka 114 změnila

- Nový `native/Spanky.NativeCore/src/activity_process_ranking.rs` provádí čistý
  bounded top-30 ranking. ABI `0x000D4A00`, crate `13.34.0`, 16bajtový kandidát
  `Mb`/`Id`; native vrací indexy vstupních položek, nikoli texty.
- `ActivityProcessSnapshotService` je native-first s původním `TopCollector`
  jako funkčním fallbackem. Produkční cesta nepřidává mezi pole `ActivityProcessEntry`.
- Zachováno je maximum 30, sestupné MB, stabilní tie-breaker podle původního
  indexu, ignorování `Id == 0` beze ztráty indexu, signed 64bitové vstupy i původní
  zaokrouhlení `WorkingSetBytes / 1048576`. XAML a `MainWindow*` se neměnily.
- Probe nad skutečnou službou i FFI: 4 096 scénářů, 513 305 řádků, 0 rozdílů;
  šest hraničních vstupů, osm raw guardů, dva fallbacky a cache/single-flight smoke.
- Produkční 30řádkový `Capture`: 89,703 ms managed vs 32,520 ms native (2,76×),
  alokace 37 600 040 vs 27 840 040 B (26 % méně).
- Debug build, `cargo clippy --all-targets -- -D warnings`, CoreTests 116/116,
  QualityTests 43/43 a formát nového Rust modulu prošly.
- Zdrojová DLL SHA `8E1D219644BBD949ACDB96F815CB253E3DAE9ADE0C2AD695D677D99CF93B6E4E`,
  840 704 B; build-fast potvrdil stejný hash.

### Další kroky

1. Vytvořit scopový content commit dávky 114.
2. Spustit strict `build-release.ps1` pod `pwsh` 7; rozhoduje `RELEASE_OK` a
   `.ai-state/LAST_RELEASE_CHECKPOINT.json`, ne exit kód roury.
3. Nainstalovat SHA-ověřený Compact installer `--silent-install` přes UAC,
   ověřit EXE/RuntimeHost/DLL/HKLM a live gate, pak vytvořit record commit.
4. Po uzavření pokračovat inventárou dalšího čistého managed jádra. DNS a
   bufferbloat zůstávají mimo cyklus; Debloater zůstává poslední.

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
