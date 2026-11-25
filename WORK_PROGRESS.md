## 17.154.0 - 26. 11. 2026, po vydání PowerShell module inventory

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 26. 11. 2026 00:51 +01:
  Source `17.154.0`, VerifiedRelease `17.153.0`, Installed `17.153.0.0`.
- Content commit `b23ecf4`, docs commit `6e239ac`; `17.153.0` je vydané a nainstalované.

### Co bylo dokončeno

- `GetManagedModulesAsync` při standardní instalaci PowerShell 7 čte sedm modulů
  přímo z `PSModulePath` a nespouští `pwsh.exe`.
- Společný helper s existující statusovou cestou zachovává výběr nejvyšší verze,
  neversionované manifesty a fallback pro nestandardní prostředí.
- Single-flight a TTL cache zůstávají; stávající smoke sčítá process i native load.
- UI, XAML, vzhled, hlas, ABI, Rust zdroje, čtyři AC `Never` a nastavení Windows se neměnily.

### Ověření a nasazení

- A/B parita `0` rozdílů; medián `3,11 ms` versus `518,19 ms`, p90 `12,00 ms`
  versus `526,04 ms`, alokace `58 384 → 43 736 B`.
- CoreTests `116/116`, QualityTests `43/43`, hlavní build `0` chyb.
- Strict `RELEASE_OK` za `127,38 s`; readonly Core `24/24`, Quality `43/43`
  a release UI/service/full smokes prošly.
- Installer SHA `66D9946FD5E285CD4738CB0891DB42285B182B77ECF7D1B11AC7B76F43D02F09`;
  instalace exit `0`, EXE/Core/RuntimeHost `17.153.0.0`, HKLM `17.153.0`.
- NativeCore SHA `A520AEF410CE59B104EFF400715CEB37B5924BEDE40AC7F04DB8B769F84E175C`
  (`880 640 B`) sedí se zdrojem. Nainstalovaný cache smoke exit `0`.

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
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
