## 17.151.0 - 25. 11. 2026, po vydání native shell-handler průchodu

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 23:37 +01:
  Source `17.151.0`, VerifiedRelease `17.150.0`, Installed `17.150.0.0`.
- Content commit `dba99b4`; `17.150.0` je vydané a nainstalované. Source obsahuje
  pouze automatický bump po strict gate, ne novou funkční dávku.

### Co bylo dokončeno

- NativeCore crate `13.66.0`, ABI `0x000D6A00`, export
  `spanky_get_shell_handler_rows_utf8`: jeden průchod čtyřmi shell roots,
  relativní registry handly, `REG_SZ`/`REG_EXPAND_SZ`, limity a kompletní verdikt.
- C# wrapper striktně dekóduje `clsid\tpath\n`; při chybě/starším ABI zůstávají
  oba původní managed skeny. Duplicity a `File.Exists` zůstávají v C#.
- Adaptivní scan používá jednu společnou cestu. UI, XAML, vzhled, hlas, čtyři AC
  `Never`, power plán a nastavení Windows se neměnily.

### Ověření a nasazení

- Parita `19/19` řádků, výsledky `1` stale / `5` duplicit. A/B 200 střídavých párů:
  medián `4,68 → 2,83 ms`, p90 `5,58 → 3,49 ms`, alokace `43 232 → 17 712 B`.
  Jde o tuto cestu včetně reflection overhead, ne o celkovou rychlost aplikace.
- Sizing `1 431 B`, zápis `1 430 B`/`19` řádků. Rust `186/186`, cargo check/Clippy,
  cílený rustfmt, build, CoreTests `116/116`, QualityTests `43/43`, full smoke
  i release-service smoke prošly.
- Strict gate `RELEASE_OK` za `133,40 s`, end-to-end `164,69 s`; readonly Core
  `24/24`, Quality `43/43` a release smokes prošly. Installer SHA
  `65DC06A72C101D9EA551EC05EFE277AAC2DD1F540E7C8CC8B352C554C467E206`.
- Instalace exit `0`; EXE/Core/RuntimeHost `17.150.0.0`, HKLM `17.150.0`,
  NativeCore SHA `51D18D210958DA5925F11D6DA4D7E957847A6472857194163F02894760AD5BDC`,
  ABI `0x000D6A00`, nainstalé rows `19` / stale `1` / duplicates `5`.

### Další krok

1. Znovu změřit další kandidáta z aktuálních produkčních hot path; nejprve baseline.
2. Zachovat managed fallback a parity contract; bez nových test files a diagnostického UI.
3. Po ověření scopovaný commit, strict release, SHA instalace a read-back.

### Neměnit

- Žádné live změny registry, služeb, firewallu, NIC, DNS, MTU, RSS, TCP, driverů,
  power plánu ani browser profilů; žádný RAM cleanup.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage znovu zkontrolovat dirty sadu a `git diff --numstat`.
