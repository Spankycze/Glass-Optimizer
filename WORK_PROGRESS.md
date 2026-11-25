## 17.150.0 - 25. 11. 2026, po vydání cíleného native čtení služeb

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 23:17 +01:
  Source `17.150.0`, VerifiedRelease `17.149.0`, Installed `17.149.0.0`.
- Content commit `b60c37f`; `17.149.0` je vydané a nainstalované. Source obsahuje
  pouze automatický bump po strict gate, ne novou funkční dávku.

### Co bylo dokončeno

- NativeCore crate `13.65.0`, ABI `0x000D6900`, export
  `spanky_query_service_statuses_utf8`: packed UTF-16 jména, cached SCM manager,
  `OpenServiceW` + `QueryServiceStatus`, stavy `1..7`, absent `0` pro `1060` i `203`.
- C# wrapper deduplikuje názvy, striktně dekóduje a ověřuje kompletní odpověď;
  grow-only buffer hint. `-1`/`null` zachovává fallback na kompletní snapshot.
- Native-first: Update Center, AI fast-demand, Fan Platform Health, Selected Fixer
  Checks, Self Diagnostics a System Repair Diagnostics. Úplná AI inventory zůstává
  na plném snapshotu; absent služba se neliší od nečitelného dotazu.
- UI, XAML, vzhled, hlas, čtyři AC `Never`, power plán a nastavení Windows beze změny.

### Ověření a nasazení

- Parity `272` řádků, duplicate/empty/invalid/missing, AI `6` řádků/`0` unreadable
  i Update Center parity prošly. A/B 120 měření wrapperu: full `1,63 ms`/`89 208 B`,
  čtyři `0,62 ms`/`32 176 B`, deset `1,22 ms`/`34 424 B`; ne tvrdit celkové zrychlení.
- Rust `186/186`, cargo check/Clippy, cílený rustfmt, build, CoreTests `116/116`,
  QualityTests `43/43`, `--full-smoke` i `--release-service-smoke` prošly.
- Plnící `build-test -Full` zablokoval stávající PowerShell profile limit
  `506,7 ms > 300 ms`; samostatný full smoke měl exit `0`.
- Strict gate `RELEASE_OK` za `127,59 s`, end-to-end `157,38 s`; readonly Core
  `24/24`, Quality `43/43` a release smokes prošly. Installer SHA
  `3AC4C427246EF7D48627D6614E2BBC6B5B209BC95A4B9F781E80CA81D8AD5158`.
- Read-back: EXE/Core/RuntimeHost `17.149.0.0`, HKLM `17.149.0`, NativeCore SHA
  `7B72355A4B3A015C8A6C63E0D34B6EFD4AE7A087AF7E12DB0F4BD14A8DC6AD87`,
  runtime ABI `0x000D6900`. Instalace skončila exit `0`.

### Další krok

1. Vybrat další měřitelný NativeCore kandidáta z aktuálních produkčních hot path.
2. Zachovat managed fallback a parity contract; ověřit stávajícím probe a cílenými
   testy, pak scopovaný commit, strict release, instalace a read-back.

### Neměnit

- Žádné živé změny služeb, firewallu, NIC, DNS, MTU, RSS, TCP, registry, driverů,
  power plánu ani browser profilů; žádný RAM cleanup a žádné diagnostické UI.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage znovu zkontrolovat dirty sadu a `git diff --numstat`.
