## 17.146.0 - 25. 11. 2026, po vydání APL2 17.145.0

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 20:10 +01:
  Source `17.146.0`, VerifiedRelease `17.145.0`, Installed `17.145.0.0`.
- APL2 content commit je `aae97b9`. Strict gate `RELEASE_OK` trval `121,73 s`,
  end-to-end `150,69 s`; installer SHA
  `8523E801CD1CAD828A45CBF98BCE27A9E932747FCF0622A818E196E1F1417949`.
- Read-back: EXE/Core/RuntimeHost `17.145.0.0`, HKLM `17.145.0`, NativeCore SHA
  `70E27A300B348A9946F8751725D85E8F4DC46AF71010FAA7A2BC972AEC23C7AA`,
  runtime ABI `0x000D6500`.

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

### Validace a nasazení

- Rust `3/3`, cílené rustfmt, `cargo clippy --lib -- -D warnings`.
- `build-test.ps1 -Force` včetně startup/section smokes prošel; exportní
  inventura `467/467`, CoreTests `116/116`, QualityTests `43/43`.
- Strict release gate a SHA-ověřená Compact instalace skončily úspěšně;
  runtime read-back potvrdil verze, HKLM, hash DLL i ABI `0x000D6500`.
- Globální `cargo fmt --check` hlásí pouze nezměněné soubory; ty nebyly přepsány.
- API compatibility baseline drift `54` zůstává nezměný a není součástí gate.

### Další krok

1. Vybrat další měřitelnou NativeCore dávku; nejbližší kandidát je přímá
   native APLS enumerace/redukce bez raw snapshot UTF-8 round-trip.
2. Zachovat managed fallback a parity contract, ověřit existujícím probe
   a cílenými testy, pak scopovaný commit a strict release.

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
