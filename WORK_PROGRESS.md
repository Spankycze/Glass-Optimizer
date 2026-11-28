## 17.158.0 - 28. 11. 2026, PawnIO moduly v payloadu + HRESULT fix

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 večer:
  Source `17.158.0`, VerifiedRelease/Installed `17.156.0`. Větev
  `publish/17.2.0-production`, push/PR neprovedeny.

### Poslední změny

- `build-release.ps1`: PawnIO moduly (`AMDFamily17`, `IntelMSR`, `LpcIO`) se
  kopírují do `appCache\assets\pawnio\modules` (host je hledá vedle exe) a
  `*.bin` jsou v `$appFiles` (fingerprint payloadu). Bez nich nebyla teplota
  CPU dostupná nikdy — payload obsahoval 0 .bin souborů.
- `process.rs`: `current_user_sid` porovnával `Error::code().0` (plný HRESULT)
  s 122; ERROR_INSUFFICIENT_BUFFER je HRESULT 0x8007007A — size-probe
  `GetTokenInformation` padal jako chyba a registrace fan agent úlohy selhala
  (`os error -2147024774` v lianli.log). Teď porovnává plný HRESULT.
- (17.157.0: `TaskRegistrationVerdict` — jistě neexistující bridge úloha smí
  být vytvořena; gate/provision logy v modulu `setup`.)

### Ověření

- Diagnostika teploty: `fan-agent-health.json` měl `Healthy:false`,
  `CpuTempC:null`, `AiMode:SensorFallback`; senzory v hostovi (sensors.rs
  `AmdFamily17` → PawnIo::load("AMDFamily17")) hledají moduly vedle exe.
  PawnIO 2.2.0 služba běží; moduly v payloadu chyběly.
- `rustfmt` čistý, clippy bez nových varování v `process.rs`, parsování
  release skriptu 0 chyb.

### Otevřené body

- Strict release 17.158.0 + instalace: ověřit teplotu v health JSON,
  bridge úlohu, exit 0 instalátoru a tray bez varování.
- Push/PR neprovedeny.
