## 17.148.0 - 25. 11. 2026, po vydání native-first katalogu služeb

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 22:07 +01:
  Source `17.148.0`, VerifiedRelease `17.147.0`, Installed `17.147.0.0`.
- Content commit `cd7ddac`; release `17.147.0` je vydaný a nainstalovaný.
  Source obsahuje jen automatický bump po strict gate, ne novou funkční dávku.

### Co bylo dokončeno

- NativeCore crate `13.63.0`, ABI `0x000D6700`:
  `spanky_get_service_catalog_utf8` čte celý service katalog jediným průchodem
  přes `SYSTEM\CurrentControlSet\Services` a vyrábí čtyři buňky na řádek.
- Rust používá relativní registry handly, společný scratch buffer, striktní typy
  hodnot a `ExpandEnvironmentStringsW` pouze pro `REG_EXPAND_SZ` s `%`.
  Nepodporovaná hodnota vrací no verdict, nikoli zkrácený katalog.
- C# parsuje snapshot přes `ReadOnlySpan<byte>` a `Utf8Parser`. Produkce je
  native-first, managed fallback zůstává; cache, single-flight, generation guard
  a `CurrentCultureIgnoreCase` řazení se neměnily.

### Ověření a nasazení

- Differential smoke: `294/294` řádků včetně pořadí, čtyři doporučené služby
  odpovídají targeted point-read, `matching=true readOnly=true`.
- Pět čerstvých procesů × pět běhů: medián mediánů `11,99 ms` managed versus
  `9,37 ms` native. Součet alokací aktuálního vlákna v pětiběžovém smoke:
  `2 418 760 B → 1 092 120 B`. Nejde o zrychlení celé aplikace.
- Rust `186/186`, cílené rustfmt/Clippy, forced build se startup/section smokes,
  service catalog smoke, buffer boundaries, fallback se starým ABI,
  CoreTests `116/116` a QualityTests `43/43` prošly.
- Strict gate `RELEASE_OK` za `131,74 s`, end-to-end `162,27 s`; readonly Core
  `24/24`, Quality `43/43` a release smokes prošly.
- Compact installer SHA
  `B59D620A2CEAC94B7172207C0D1B11CC35B2A6DB2407FD35A68E355E3D030943`.
- Read-back: EXE/Core/RuntimeHost `17.147.0.0`, HKLM `17.147.0`, NativeCore SHA
  `7C0EAFB7F9E95BCC072C6010DDBDB9E88EC8E4E0E62B121EE2BAA19809CE0AC7`,
  runtime ABI `0x000D6700`.

### Další krok

1. Vybrat další měřitelný NativeCore kandidáta z aktuálních produkčních hot path.
2. Zachovat managed fallback a parity contract; ověřit stávajícím probe a cílenými
   testy, pak scopovaný commit, strict release, instalace a read-back.

### Známé neblokující odchylky

- Strict gate zaznamenal varování smoke timingu `software-updater`
  (`11 695 ms` proti limitu `10 268 ms`), ale `RELEASE_OK` i perf history prošly.
- Globální rustfmt hlásí stávající odchylky v nedotčených modulech; cílená
  kontrola `service_catalog.rs` a `lib.rs` s `skip_children=true` prošla.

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
