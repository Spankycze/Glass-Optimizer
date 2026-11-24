## 17.115.0 - 24. 11. 2026, Dávka 113: minutové agregace procesů nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 18:34:
  Source `17.115.0`, VerifiedRelease `17.114.0`, Installed `17.114.0.0`.
  Source se nepoužívá jako důkaz instalace.
- Release evidence dávky 112 bylo opraveno doplněním strojově čitelného SHA do
  `RESUME.md`; svěžý gate vrátil `VERIFIED_CHECKPOINT_DESKTOP_HASH`.
- Dávka 112: obsahový commit `1f94f1c`, record `91b6dfb`, strict brána
  `RELEASE_OK total=124,72s`, instalace exit 0. Installer SHA
  `18D67FCDC65ECFACA54CA2836BC196F4A5FFF71E55A2E6E7E1C7648EA12DCBB4`.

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
- Benchmark 2,682 ms managed vs 6,274 ms native; obě cesty 0 B. Port je
  architekturní, native FFI je přibližně 2,34× pomalejší; žádné zrychlení se netvrdí.
- `cargo check`, `cargo clippy --all-targets -- -D warnings` a Release build
  prošly. Specializovaní review agenti nebyli dostupní; review proveden ručně
  nad celým diffem a sondou.

### Další kroky

1. Dokončit 116/116 CoreTests, 43/43 QualityTests a Release kompilaci.
2. Přidat scopovaný content commit, pak `build-release.ps1` pod `pwsh` 7.
3. Nainstalovat SHA-ověřený Compact installer `--silent-install` přes UAC,
   ověřit EXE/RuntimeHost/DLL/HKLM a live gate, aktualizovat handoff a record.
4. DNS a bufferbloat zůstávají kvůli síťové orchestraci mimo tenhle cyklus.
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
