## 17.153.0 - 26. 11. 2026, po vydání native Task Command

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 26. 11. 2026 00:17 +01:
  Source `17.153.0`, VerifiedRelease `17.152.0`, Installed `17.152.0.0`.
- Content commit `382b326`; `17.152.0` je vydané a nainstalované. Source má
  pouze automatický bump po strict gate.

### Co bylo dokončeno

- NativeCore crate `13.68.0`, ABI `0x000D6C00`, export
  `spanky_read_task_command_utf8` čte první `<Command>` z jednoho Task Scheduler
  XML souboru do limitu `1 MiB`. Podporuje UTF-8 a UTF-16 LE/BE s BOM,
  case-insensitive tagy, stávající HTML dekodér a trim whitespace/uvozovek.
- Při chybě, neplatném kódování, chybějícím tagu nebo starším ABI vrací `-1`
  a běží původní managed čtení. Expandování proměnných, rootedness a finální
  existence executable zůstávají v C#.
- UI, XAML, vzhled, hlas, čtyři AC `Never`, power plán a nastavení Windows se neměnily.

### Ověření a nasazení

- Probe: `10/10` syrových i finálních shod na skutečných task XML, `7/7`
  syntetických shod a správný fallback pro nevalidní UTF-8. Sizing i krátký
  buffer `79 B`; detekce chybějícího executable zůstala `1`.
- Tři běhy po 300 střídavých párech: native medián přibližně `1–2 %` pomalejší,
  p90 `2–3 %` rychlejší; alokace `179 752 → 23 960 B` (`86,7 %` méně).
- Rust `186/186`, check/Clippy, cílený rustfmt, build, CoreTests `116/116`,
  QualityTests `43/43`, full i release-service smoke prošly.
- Strict `RELEASE_OK` za `133,44 s`; readonly Core `24/24`, Quality `43/43`
  a release UI/service/full smokes prošly. Installer SHA
  `DF9AD5027FA40221DB18AD6A26E8EE9D86B72E42DAC5E239C977FAC7DBDB5B16`.
- Instalace exit `0`; EXE/Core/RuntimeHost `17.152.0.0`, HKLM `17.152.0`,
  NativeCore SHA `A520AEF410CE59B104EFF400715CEB37B5924BEDE40AC7F04DB8B769F84E175C`
  (`880 640 B`), ABI `0x000D6C00`; nainstalá parita `10/10` / `10/10`.

### Další krok

1. Navázat další měřitelnou dávkou z aktuálních produkčních hot path; bez baseline
   nic nepřebírat a textová pravidla nad drženými stringy neportovat jen pro čas.
2. Zachovat managed fallback, parity a stávající test/release brány.
3. Po ověření scopovaný commit, strict release, SHA instalace a read-back.

### Neměnit

- Žádné live změny registry, služeb, firewallu, NIC, DNS, MTU, RSS, TCP, driverů,
  power plánu ani browser profilů; žádný RAM cleanup.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage znovu zkontrolovat aktuální dirty sadu a `git diff --numstat`.
