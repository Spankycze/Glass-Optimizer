## 17.160.0 - 28. 11. 2026, bridge lifecycle diagnostika

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 večer:
  Source `17.160.0`, VerifiedRelease/Installed `17.159.0`. Větev
  `publish/17.2.0-production`, push/PR neprovedeny.

### Poslední změny

- `hardware_bridge.rs`: lifecycle mostu (READY s backend/stamp, LOOP_BREAK
  s důvodem, REGISTRATION_MISMATCH s actual/expected, STOPPED) logován do
  modulu `setup` — INFO hot hardware modulů se zahazuje a tiché ukončení
  mostu bylo nediagnostikovatelné.

### Řetěz diagnózy (SYSTEM context, dokázané fakty)

- Stamp soubor: SYSTEM ho čte správně (`actual="17.159.0|C:\Program Files\
  Spankyho Optimizer\..."` z MISMATCH logu); cesta, ACL i obsah sedí.
- Senzory fungují jako SYSTEM: staging most 17.160 s odpovídajícím stampem
  žil a psal snapshot s `CpuTempC=56.4` přes PawnIO (AMDFamily17).
- Produkční 17.159 most se stejným stampem se láme na první iteraci smyčky
  (READY→STOPPED ve stejnou ms). Instalovaný exe obsahuje opravy z 17.159
  (string „registration stamp kept for retry" přítomen). Rozdíl oproti
  funkčnímu staging běhu zůstává nevysvětlen; 17.160 přináší diagnostiku,
  která to při instalaci rozlíší.

### Ověření

- `build-test.ps1 -Force` 17.159.0: exit 0. Clippy čistý, readonly sonda exit 0.
- LIVE: snapshot s teplotou (`CpuTempC=56.4`) zapsán mostem 17.160 (staging
  SYSTEM test) do `SpankyhoOptimizer\HardwareBridge` — zapisovací cesta funguje.

### Otevřené body

- Strict release 17.160.0 + instalace; ověřit fresh snapshot + `Healthy:true`.
- Push/PR neprovedeny.
