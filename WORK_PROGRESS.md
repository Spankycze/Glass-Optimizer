## 17.145.0 - 25. 11. 2026, APL2 před strict gate

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 20:04 +01:
  Source `17.145.0`, VerifiedRelease `17.144.0`, Installed `17.144.0.0`.
- Předchozí release record je `f0cf457`; nasazená 17.144.0 má installer SHA
  `BB56E3172CC0C6E3E39F40619736C73F2E71CA97CD48121CE0BED0D6DB87C093`.
- Nový crate `13.61.0` a ABI `0x000D6500` zatím nejsou nasazené.

### Co bylo dokončeno

- Textové `APLS1` summary je nahrazené binárním `APL2`; Rust zapisuje
  little-endian layout a C# používá strict binary decoder. Raw mode-8 snapshot
  zůstává v unmanaged bufferu, managed fallback a sizing chování zůstávají.
- Dekodér ověřuje magic, flag masky, počty, procenta, retained masku, sedm
  targetů, PID/instance a CPU-present konzistenci, strict UTF-8 i trailing data.
- NativeCore crate `13.61.0`, ABI `0x000D6500`; export
  `spanky_reduce_adaptive_process_load_binary` je zapojený, starší textový export pryč.
- Differential probe: 4 096 scénářů, 5 860 counter, 7 624 coverage, 22 096 percent
  a 4 152 load summary, `diffs=0`. Pevných 384 řádků / 3 000 kol: alokace celé
  managed/native cesty `309 528 064 → 2 664 064 B`; summary `361 → 333 B`.
  Žádné tvrzení o zrychlení, čas je v rozptylu.

### Validace

- Rust `3/3`, cílené rustfmt, `cargo clippy --lib -- -D warnings`.
- `build-test.ps1 -Force` včetně startup/section smokes prošel; NativeCore SHA
  po tomto buildu `70E27A300B348A9946F8751725D85E8F4DC46AF71010FAA7A2BC972AEC23C7AA`.
- Exportní inventura `467/467`, žádné mrtvé exporty; CoreTests `116/116`,
  QualityTests `43/43`. `git diff --check` s `cr-at-eol` prošel.
- Globální `cargo fmt --check` hlásí pouze nezměněné soubory; ty nebyly přepsány.
- API compatibility baseline drift `54` zůstává nezměný a není součástí gate.

### Další krok

1. Zkontrolovat finální diff a vytvořit scoped content commit APL2.
2. Spustit strict release gate `17.145.0`, nainstalovat SHA-ověřený Compact
   installer a ověřit EXE/Core/RuntimeHost/HKLM, hash DLL a runtime ABI.
3. Po live gate aktualizovat changelog/handoff a vytvořit release record commit.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v guard skriptu. Živý power plán nedlábit.
- UI, XAML, vzhled ani hlas neměnit. Žádné diagnostické panely, nové metriky
  ani duplicate controls. Žádné živé změny NIC, DNS, registry, driverů, služeb
  či browser profilů; žádný RAM cleanup.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
