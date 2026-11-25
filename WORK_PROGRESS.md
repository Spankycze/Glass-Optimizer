## 17.149.0 - 25. 11. 2026, cílené native čtení stavů služeb

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 23:12 +01:
  Source `17.149.0`, VerifiedRelease `17.148.0`, Installed `17.148.0.0`.
- Předchozí release `17.148.0` je vydaná a nainstalovaná. Aktuální Source obsahuje
  rozpracovanou SCM dávku a dosud není nové ověřené vydání.

### Hotová implementace

- NativeCore crate `13.65.0`, ABI `0x000D6900`, export
  `spanky_query_service_statuses_utf8`: packed UTF-16 jména, cached SCM manager,
  `OpenServiceW` + `QueryServiceStatus`, stavy `1..7`, absent `0` pro `1060` i `203`.
- C# wrapper deduplikuje názvy, striktně dekóduje a ověřuje kompletní odpověď;
  grow-only buffer hint. `-1`/`null` znamená fallback na kompletní snapshot.
- Native-first jsou Update Center, AI fast-demand, Fan Platform Health,
  Selected Fixer Checks, Self Diagnostics a System Repair Diagnostics.
  Kompletní AI Discovery inventory zůstává na plném snapshotu.
- UI, XAML, vzhled, hlas, čtyři AC `Never`, power plán a nastavení Windows beze změny.

### Ověření

- Debug ABI `0x000D6900`, parity nad `272` řádky, duplicate/empty/invalid/missing,
  AI parity `6` řádků/`0` unreadable a Update Center parity prošly.
- A/B wrapperu, 120 střídavých měření: full `1,63 ms`/`89 208 B`, čtyři služby
  `0,62 ms`/`32 176 B`, deset služeb `1,22 ms`/`34 424 B`; jde o cestu včetně
  reflection overhead, ne o celkovou rychlost aplikace.
- Rust `186/186`, cargo check/Clippy, cílený rustfmt, C# build, CoreTests `116/116`,
  QualityTests `43/43`, `--full-smoke` a `--release-service-smoke` prošly.
- Plnící `build-test.ps1 -NoBuild -Full -ForceTests` se zastavil před testy na
  PowerShell profilu `506,7 ms > 300 ms`; samostatný `--full-smoke` měl exit `0`.
- Debug NativeCore SHA `7B72355A4B3A015C8A6C63E0D34B6EFD4AE7A087AF7E12DB0F4BD14A8DC6AD87`.

### Další krok

1. Zkontrolovat whitespace a vytvořit scopovaný content commit.
2. Spustit strict `build-release.ps1` pro `17.149.0`, ověřit `RELEASE_OK` a checkpoint.
3. Nainstalovat SHA-ověřený oficiální Compact installer, provést read-back,
   aktualizovat release záznam a zkontrolovat čistý pracovní strom.

### Neměnit

- Žádné živé změny služeb, firewallu, NIC, DNS, MTU, RSS, TCP, registry, driverů,
  power plánu ani browser profilů; žádný RAM cleanup a žádné diagnostické UI.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage znovu zkontrolovat dirty sadu a `git diff --numstat`.
