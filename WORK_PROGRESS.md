## 17.152.0 - 25. 11. 2026, po vydání native Auto služeb

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 23:55 +01:
  Source `17.152.0`, VerifiedRelease `17.151.0`, Installed `17.151.0.0`.
- Content commit `7edbc69`; `17.151.0` je vydané a nainstalované. Source má
  pouze automatický bump po strict gate, ne novou funkční dávku.

### Co bylo dokončeno

- NativeCore crate `13.67.0`, ABI `0x000D6B00`, export
  `spanky_get_auto_service_rows_utf8`: jeden průchod
  `HKLM\SYSTEM\CurrentControlSet\Services`, relativní registry handly a
  `name\timagePath\n` pro všechny služby s `Start=2`.
- `ImagePath` zůstává syrový včetně `REG_EXPAND_SZ`; filtry, expandování a
  whitelist zůstávají v C#. Chyba, nepodporovaný typ nebo starší ABI zachovávají
  původní managed enumeraci; částečný výsledek se nepublikuje.
- UI, XAML, vzhled, hlas, čtyři AC `Never`, power plán a nastavení Windows se neměnily.

### Ověření a nasazení

- Parita `85/85` syrových Auto záznamů i `25/25` finálních řádků. A/B 300
  střídavých párů: medián `9,79 → 9,30 ms`, alokace `267 616 → 43 568 B`.
  Jde o tuto cestu včetně reflection overhead, ne o celkovou rychlost aplikace.
- Sizing i krátký buffer `5 738 B`. Rust `186/186`, check/Clippy, cílený rustfmt,
  build, CoreTests `116/116`, QualityTests `43/43`, full smoke a release-service
  smoke prošly.
- Strict gate `RELEASE_OK` za `122,14 s`, end-to-end `151,27 s`; readonly Core
  `24/24`, Quality `43/43` a release smokes prošly. Installer SHA
  `E0404D4BDA447F62E9D4CE15E9531045B87BE6713646F9C55B7CF476BD382F06`.
- Instalace exit `0`; EXE/Core/RuntimeHost `17.151.0.0`, HKLM `17.151.0`,
  NativeCore SHA `D4193A56C61780FE01322CBD133FB1869F420090334207F54B6AAA271E90BB71`,
  ABI `0x000D6B00`, nainstalá parita `85/85` / `25/25`.

### Další krok

1. Změřit další kandidáta z aktuálních produkčních hot path; nejprve baseline.
   `TaskExecutableMissing` zůstává neměřený.
2. Zachovat managed fallback a parity contract; bez nových test files a diagnostického UI.
3. Po ověření scopovaný commit, strict release, SHA instalace a read-back.

### Neměnit

- Žádné live změny registry, služeb, firewallu, NIC, DNS, MTU, RSS, TCP, driverů,
  power plánu ani browser profilů; žádný RAM cleanup.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage znovu zkontrolovat dirty sadu a `git diff --numstat`.
