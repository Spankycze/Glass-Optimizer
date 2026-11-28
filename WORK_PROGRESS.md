## 17.163.0 - 28. 11. 2026, hover popup se zavírá po odjetí myši

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 večer:
  Source `17.163.0`, VerifiedRelease/Installed `17.162.0`. Větev
  `publish/17.2.0-production`, push/PR neprovedeny.

### Poslední změny (hlášení: popup zůstává otevřený po najetí myší)

- `tray.rs`: konstanty `NIN_POPUPOPEN/NIN_POPUPCLOSE` opraveny na
  `WM_USER + 6 / + 7` (0x0406/0x0407) podle shellapi.h na tomto stroji i podle
  C# servisního kontraktu. Hodnoty 0x0404/0x0405 od shellu nikdy nedorazily,
  takže se hover popup zavíral jen syntetickou test zprávou a po odjetí myši
  zůstával otevřený. Devtools smoke (`test-fan-tray-hover.ps1`) není součástí
  release brány, proto to validace nezachytila.

### Řetěz ověření

- rustfmt + clippy čisté, readonly sonda exit 0, build 17.163.0 OK.
- Po instalaci: `test-fan-tray-hover.ps1 -ShowHover` musí projít
  (0x0406 open + 0x0407 close) a uživatel potvrdí zavření myší.

### Otevřené body

- Strict release 17.163.0 + instalace + tray smoke PASS.
- Push/PR neprovedeny.
