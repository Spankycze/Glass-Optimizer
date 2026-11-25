# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 23:37 +01:
  Source `17.151.0`, VerifiedRelease `17.150.0`, Installed `17.150.0.0`.
- Content commit `dba99b4`; `17.150.0` je vydané a nainstalované. Source má
  pouze automatický bump po strict gate.

## Co je hotovo

- NativeCore crate `13.66.0`, ABI `0x000D6A00`:
  `spanky_get_shell_handler_rows_utf8` čte čtyři shell-handler roots jedním průchodem.
- Řádky `clsid\tpath\n`, absence InprocServer32 `-`; neúplný verdikt `-1`/`null`
  zachovává oba managed fallbacky. Duplicity a filesystemová kontrola zůstávají v C#.
- Adaptivní scan teď obě počítadla získává společně. UI/XAML/vzhled/hlas a power plán beze změny.
- Parita `19/19`, stale `1`, duplicates `5`. A/B 200 párů: medián `4,68 → 2,83 ms`,
  alokace `43 232 → 17 712 B`; nikoli tvrzení o celkové rychlosti aplikace.
- Sizing `1 431 B`, payload `1 430 B`. Rust `186/186`, check/Clippy/rustfmt, build,
  CoreTests `116/116`, QualityTests `43/43`, full i release-service smoke prošly.
- Strict `RELEASE_OK` za `133,40 s`; installer SHA `65DC06A72C101D9EA551EC05EFE277AAC2DD1F540E7C8CC8B352C554C467E206`.
- Instalace exit `0`; EXE/Core/RuntimeHost `17.150.0.0`, HKLM `17.150.0`,
  NativeCore SHA `51D18D210958DA5925F11D6DA4D7E957847A6472857194163F02894760AD5BDC`,
  ABI `0x000D6A00`, nainstalé rows `19` / stale `1` / duplicates `5`.

## Další krok

1. Změřit další kandidáta z aktuálních produkčních hot path; bez implementace bez baseline.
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
