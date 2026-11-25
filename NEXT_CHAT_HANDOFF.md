# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 23:17 +01:
  Source `17.150.0`, VerifiedRelease `17.149.0`, Installed `17.149.0.0`.
- Content commit `b60c37f`; `17.149.0` je vydané a nainstalované. Source má
  pouze automatický bump po strict gate.

## Co je hotovo

- NativeCore crate `13.65.0`, ABI `0x000D6900`:
  `spanky_query_service_statuses_utf8` čte jen požadované služby přes cached SCM.
- Stavy `1..7`, absent `0` pro `1060`/`203`; neúplný verdikt `-1`/`null`
  zachovává fallback na kompletní snapshot. C# validuje UTF-8 a všechny řádky.
- Native-first: Update Center, AI fast-demand, Fan Platform Health, Selected Fixer
  Checks, Self Diagnostics a System Repair Diagnostics. Úplná AI inventory ne.
- Parity `272` řádků, edge cases, AI `6` řádků/`0` unreadable i Update parity prošly.
- A/B 120 měření: full `1,63 ms`/`89 208 B`, čtyři `0,62 ms`/`32 176 B`,
  deset `1,22 ms`/`34 424 B`; ne tvrdit celkové zrychlení aplikace.
- Rust `186/186`, cargo check/Clippy, cílený rustfmt, build, CoreTests `116/116`,
  QualityTests `43/43`, `--full-smoke` a `--release-service-smoke` prošly.
- Plnící `build-test -Full` zablokoval stávající PowerShell profile limit
  `506,7 ms > 300 ms`; samostatný full smoke měl exit `0`.
- Strict `RELEASE_OK` za `127,59 s`; installer SHA `3AC4C427…AD5158`.
- Read-back EXE/Core/RuntimeHost `17.149.0.0`, HKLM `17.149.0`, NativeCore SHA
  `7B72355A…A8DC6AD87`, runtime ABI `0x000D6900`; instalace exit `0`.

## Další krok

1. Vybrat další měřitelný NativeCore kandidáta z aktuálních produkčních hot path.
2. Zachovat managed fallback a parity contract; ověřit stávajícím probe a cílenými
   testy, pak scopovaný commit, strict release, instalace a read-back.

## Neměnit

- Čtyři AC `Never` v apply/read-back/UI i čtyři `call :ensure` guard skriptu.
- Žádné live změny služeb, firewallu, NIC, DNS, MTU, RSS, TCP, registry, driverů,
  power plánu ani browser profilů; žádný RAM cleanup.
- UI/XAML/vzhled/hlas beze změny; žádné diagnostické panely či nové metriky.
- CoreTests 9 zdrojů/116 testů a QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
