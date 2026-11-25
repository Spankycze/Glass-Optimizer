## 17.147.0 - 25. 11. 2026, native-first katalog služeb

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 21:56 +01:
  Source `17.147.0`, VerifiedRelease `17.146.0`, Installed `17.146.0.0`.
- Zdroj obsahuje novou funkční dávku; strict release a instalace ještě neproběhly.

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

### Ověření

- Differential smoke: `294/294` řádků včetně pořadí, čtyři doporučené služby
  odpovídají targeted point-read, `matching=true readOnly=true`.
- Pět čerstvých procesů × pět běhů: medián mediánů `11,99 ms` managed versus
  `9,37 ms` native. Součet alokací aktuálního vlákna v pětiběžovém smoke:
  `2 418 760 B → 1 092 120 B`. Nejde o zrychlení celé aplikace.
- Finální smoke: `rows=294`, managed `10,59 ms`, native `8,85 ms`,
  targeted `0,95 ms`; buffer boundaries a fallback se starým ABI prošly.
- Rust `186/186`, cílené rustfmt/Clippy, forced build se startup/section smokes,
  CoreTests `116/116` a QualityTests `43/43` prošly.

### Další krok

1. Scopovaný content commit této dávky.
2. `CHANGELOG.md` blok `17.147.0`, strict `build-release.ps1`, kontrola
   `RELEASE_OK` a `.ai-state/LAST_RELEASE_CHECKPOINT.json`.
3. SHA-ověřená Compact instalace, read-back EXE/Core/RuntimeHost, HKLM a DLL/ABI,
   pak release record commit a aktualizace handoffu.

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
