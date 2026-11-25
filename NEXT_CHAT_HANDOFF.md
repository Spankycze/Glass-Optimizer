# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 23:55 +01:
  Source `17.152.0`, VerifiedRelease `17.151.0`, Installed `17.151.0.0`.
- Content commit `7edbc69`; `17.151.0` je vydané a nainstalované. Source má
  pouze automatický bump po strict gate.

## Co je hotovo

- NativeCore crate `13.67.0`, ABI `0x000D6B00`:
  `spanky_get_auto_service_rows_utf8` čte všechny Auto služby jedním průchodem.
- Řádky `name\timagePath\n`, syrový `ImagePath`; neúplný verdikt `-1`/`null`
  zachovává managed fallback. Filtry a expandování zůstávají v C#.
- Parita `85/85` syrových i `25/25` finálních řádků. A/B 300 párů: medián
  `9,79 → 9,30 ms`, alokace `267 616 → 43 568 B`; nikoli tvrzení o celkové rychlosti.
- Sizing `5 738 B`. Rust `186/186`, check/Clippy/rustfmt, build, CoreTests
  `116/116`, QualityTests `43/43`, full i release-service smoke prošly.
- Strict `RELEASE_OK` za `122,14 s`; installer SHA
  `E0404D4BDA447F62E9D4CE15E9531045B87BE6713646F9C55B7CF476BD382F06`.
- Instalace exit `0`; EXE/Core/RuntimeHost `17.151.0.0`, HKLM `17.151.0`,
  NativeCore SHA `D4193A56C61780FE01322CBD133FB1869F420090334207F54B6AAA271E90BB71`,
  ABI `0x000D6B00`, nainstalá parita `85/85` / `25/25`.

## Další krok

1. Změřit další kandidáta z aktuálních produkčních hot path; `TaskExecutableMissing`
   zůstává neměřený. Bez implementace bez baseline.
2. Zachovat managed fallback a parity; používat stávající cílené testy/probe.
3. Po ověření scopovaný commit, strict release, SHA instalace, read-back a release record.

## Neměnit

- Čtyři AC `Never` v apply/read-back/UI i čtyři `call :ensure` guard skriptu.
- Žádné live změny registry, služeb, firewallu, NIC, DNS, MTU, RSS, TCP, driverů,
  power plánu ani browser profilů; žádný RAM cleanup.
- UI/XAML/vzhled/hlas beze změny; žádné diagnostické panely či nové metriky.
- CoreTests 9 zdrojů/116 testů a QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
