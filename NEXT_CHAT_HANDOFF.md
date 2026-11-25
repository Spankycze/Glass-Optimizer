# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 26. 11. 2026 00:17 +01:
  Source `17.153.0`, VerifiedRelease `17.152.0`, Installed `17.152.0.0`.
- Content commit `382b326`; `17.152.0` je vydané a nainstalované. Source má
  pouze automatický bump po strict gate.

## Co je hotovo

- NativeCore crate `13.68.0`, ABI `0x000D6C00`:
  `spanky_read_task_command_utf8` čte a dekóduje první `<Command>` z task XML.
- Native-first cesta zachovává managed fallback; expandování proměnných,
  `Path.IsPathRooted` a finální `File.Exists` zůstávají v C#.
- Parita `10/10` syrových i `10/10` finálních výsledků, `7/7` syntetických shod,
  nevalidní UTF-8 používá fallback. Sizing `79 B`.
- Tři A/B běhy po 300 párech: medián native přibližně `1–2 %` pomalejší,
  p90 `2–3 %` rychlejší, alokace `179 752 → 23 960 B`.
- Rust `186/186`, CoreTests `116/116`, QualityTests `43/43`, full i release-service
  smoke prošly. Strict `RELEASE_OK` za `133,44 s`.
- Installer SHA `DF9AD5027FA40221DB18AD6A26E8EE9D86B72E42DAC5E239C977FAC7DBDB5B16`.
- Instalace exit `0`; EXE/Core/RuntimeHost `17.152.0.0`, HKLM `17.152.0`,
  NativeCore SHA `A520AEF410CE59B104EFF400715CEB37B5924BEDE40AC7F04DB8B769F84E175C`,
  ABI `0x000D6C00`, nainstalá parita `10/10` / `10/10`.

## Další krok

1. Změřit další kandidáta z aktuálních produkčních hot path; bez implementace
   bez baseline a bez jasně prokázaného přínosu.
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
