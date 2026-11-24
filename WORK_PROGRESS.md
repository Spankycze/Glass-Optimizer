## 17.124.0 - 24. 11. 2026, Dávka 122: AI experiment lease gate nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:26 +01:
  Source `17.124.0`, VerifiedRelease `17.123.0`, Installed `17.123.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Poslední ověřený Compact na desktopu je `17.123.0`, SHA
  `29866CA8D49022A34F48D14ABA6CA2BB5BD6461C04310C46155330657D1F145D`.
- Předchozí release je uzavřená record commitem `e5cb24a`; working tree byl před
  dávkou 122 čistý.

### Co dávka 122 mění

- `native/Spanky.NativeCore/src/ai_experiment_lease.rs` přebírá tři čistá lease
  rozhodnutí: wall-clock expiraci, monotonic expiraci a expiraci osiřelého lease.
- ABI `0x000D5200`, crate `13.42.0`; tři scalar exporty bez pointerů a bez `unsafe`.
  Neplatné `DateTime` ticky a neznámé flag bity vrací `-1`, jinak `0/1`.
- C# `AiPerformanceExperimentCoordinator` je native-first s kompletním managed
  fallbackem. Živý file lease zůstává absolutní brankou; expiry času jej sám
  neodebere. Veřejné API, I/O, logování a stav experimentu zůstávají v C#.
- XAML, `MainWindow*`, hardwarové I/O, vzhled a nastavení Windows se neměnily.

### Ověření

- Differential probe: 13 343 porovnání, 0 rozdílů; 15 hraničních vstupů,
  75 raw guardů a tři fallback cesty. Zahrnuty `DateTime.MinValue/MaxValue`,
  přesný timeout, zpětný skok, `long.MinValue/MaxValue` a všechny flag kombinace.
- Benchmark: 10,127 ms managed vs 30,867 ms native (3,05× pomalejší);
  40 B vs 40 B. Port je architektonický; žádné zrychlení se netvrdí.
- `rustfmt`, `cargo check --locked`, Clippy `--lib -- -D warnings`, native build,
  `build-fast.ps1`, CoreTests 116/116 a QualityTests 43/43 prošly.
- NativeCore má 847 872 B a SHA
  `0B5CC15147819BC6F998FFCEE454943F51EEBCAFF0EEDC63ABA98794F5B02801`.
- Specializovaní review agenti byli nedostupní (`sonnet unavailable`); revizi
  provedl hlavní agent nad skutečným diffem, raw FFI guardy a fallback cestami.

### Další kroky

1. Vytvořit scoped content commit se zdroji, DLL, probe a dokumentací.
2. Spustit strict release `17.124.0` a hodnotit `RELEASE_OK` plus checkpoint.
3. Nainstalovat SHA-ověřený Compact přes UAC, ověřit EXE/RuntimeHost/Core/NativeCore
   a HKLM, vytvořit record commit a znovu ověřit čistý strom.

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
