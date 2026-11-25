# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 21:56 +01:
  Source `17.147.0`, VerifiedRelease `17.146.0`, Installed `17.146.0.0`.
- Zdroj obsahuje novou native-first dávku pro service katalog; strict release
  a instalace ještě neproběhly.

## Co je hotovo

- NativeCore crate `13.63.0`, ABI `0x000D6700`:
  `spanky_get_service_catalog_utf8` čte celý service katalog jediním průchodem
  přes `SYSTEM\CurrentControlSet\Services` a vrací `name/start/display/image`.
- Rust používá relativní registry handly, striktní `REG_DWORD`, `REG_SZ` a
  `REG_EXPAND_SZ`, rozbalí environment proměnné pouze při `%` a při jakékoli
  nepodporované hodnotě vrací no verdict. C# parsuje UTF-8 bez celého textu
  a polí řádků/buněk; managed fallback zůstává.
- Cache, single-flight, generation guard a `CurrentCultureIgnoreCase` řazení
  zůstaly beze změny.
- Differential smoke: `294/294` řádků včetně pořadí, čtyři doporučené služby
  odpovídají targeted point-read. Pět čerstvých procesů × pět běhů měřilo
  medián `11,99 → 9,37 ms`; součet alokací aktuálního vlákna v pětiběžovém
  smoke klesl `2 418 760 B → 1 092 120 B`. Nejde o zrychlení celé aplikace.
- Rust `186/186`, cílené rustfmt/Clippy, forced build se startup/section smokes,
  service catalog smoke, buffer boundaries, fallback se starým ABI,
  CoreTests `116/116` a QualityTests `43/43` prošly.

## Další krok

1. Vytvořit scopovaný content commit nové dávky.
2. Spustit strict `build-release.ps1`; rozhoduje `RELEASE_OK` a
   `.ai-state/LAST_RELEASE_CHECKPOINT.json`, ne samotný exit code.
3. Provést SHA-ověřenou Compact instalaci, read-back EXE/Core/RuntimeHost,
   HKLM `SpankyhoOptimizer`, nainstalovanou NativeCore DLL a runtime ABI.
4. Vytvořit release record commit a nahradit tento handoff novým ověřeným stavem.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML, vzhled ani hlas neměnit. Žádné diagnostické panely, nové metriky
  ani duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
