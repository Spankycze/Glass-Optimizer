## 17.153.0 - 26. 11. 2026, PowerShell module inventory bez pwsh

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 26. 11. 2026 00:42 +01:
  Source `17.153.0`, VerifiedRelease `17.152.0`, Installed `17.152.0.0`.
- Content commit `b23ecf4`; strict release pro `17.153.0` čeká na opakování
  po opravě release poznámek.

### Co bylo dokončeno

- `GetManagedModulesAsync` při standardní instalaci PowerShell 7 čte sedm modulů
  přímo z `PSModulePath` a nespouští `pwsh.exe`.
- Společný helper s existující statusovou cestou zachovává výběr nejvyšší verze,
  neversionované manifesty a fallback pro nestandardní prostředí.
- Single-flight a TTL cache zůstávají; stávající smoke sčítá process i native load.
- UI, XAML, vzhled, hlas, ABI, Rust zdroje, čtyři AC `Never` a nastavení Windows se neměnily.

### Ověření

- A/B parita `0` rozdílů; medián `3,11 ms` versus `518,19 ms`, p90 `12,00 ms`
  versus `526,04 ms`, alokace `58 384 → 43 736 B`.
- CoreTests `116/116`, QualityTests `43/43`, hlavní build `0` chyb.
- První strict pokus selhal před dokončením v UI smoke: `CHANGELOG.md` ještě
  začínal `17.152.0`. Release poznámky jsou opravené; brána se musí zopakovat celá.

### Další krok

1. Zopakovat strict release, ověřit `RELEASE_OK`, checkpoint a release-time history.
2. Nainstalovat SHA-ověřený Compact installer běžným UAC a provést read-back.
3. Zapsat finální výsledek do CHANGELOGu, handoffu a release recordu.

### Neměnit

- Žádné live změny registry, služeb, firewallu, NIC, DNS, MTU, RSS, TCP, driverů,
  power plánu ani browser profilů; žádný RAM cleanup.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
