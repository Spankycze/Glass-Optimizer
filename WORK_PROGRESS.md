## 17.125.0 - 24. 11. 2026, Dávka 122 uzavřena: AI experiment lease gate nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:39 +01:
  Source `17.125.0`, VerifiedRelease `17.124.0`, Installed `17.124.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `1C96A11FB806EA5A7504396AAAEA2E994A3253BF737C8858AE7BC3E7E7E11DBD`.
- Content commit dávky je `02aed61`; strict release proběhl za 128,30 s
  s `RELEASE_OK` a checkpointem `outcome=OK`.

### Co bylo dokončeno

- `ai_experiment_lease.rs` přebírá wall-clock, monotonic a may-expire lease
  rozhodnutí. ABI `0x000D5200`, crate `13.42.0`, tři scalar exporty bez `unsafe`.
- C# je native-first s managed fallbackem. Držený file lease zůstává absolutní
  brankou; samotný timeout jej neodebere. Veřejné API, I/O a stav zůstaly v C#.
- Differential probe: 13 343 porovnání, 0 rozdílů; 15 hraničních vstupů,
  75 raw guardů a tři fallback cesty. Benchmark 3,05× pomalejší; jde o
  architektonický port a žádné zrychlení se netvrdí.
- `rustfmt`, Rust check/Clippy/build, build-fast, CoreTests 116/116 a
  QualityTests 43/43 prošly. XAML, `MainWindow*`, hardwarové I/O a vzhled
  se neměnily.

### Nasazení

- Compact `17.124.0` nainstalován `--silent-install` přes UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.124.0.0`; HKLM hlásí `17.124.0`.
- NativeCore má 847 872 B a SHA
  `0B5CC15147819BC6F998FFCEE454943F51EEBCAFF0EEDC63ABA98794F5B02801`.

### Další krok

- Vybrat další čisté managed rozhodovací/stavové jádro podle aktivního migračního
  plánu, implementovat native-first fallback, ověřit paritu a uzavřít release.
- Debloater zůstává poslední; DNS a bufferblot zůstávají mimo cyklus.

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
