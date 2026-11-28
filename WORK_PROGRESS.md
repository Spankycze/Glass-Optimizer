## 17.159.0 - 28. 11. 2026, hardware telemetrie bridge opravena

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 večer:
  Source `17.159.0`, VerifiedRelease/Installed `17.158.0`. Větev
  `publish/17.2.0-production`, push/PR neprovedeny.

### Poslední změny (bridge host nezůstával běžet)

- `paths.rs`: `hardware_bridge_root` → `C:\Program Files\SpankyhoOptimizer\HardwareBridge`
  (bez mezery) — přesně tam, kde čte/zapisuje spravovaná
  `HardwareTelemetryBridgeService` a kde leží registrační stamp z provisioning.
- `hardware_bridge.rs`: `read_registration` vrací pro neexistující soubor
  `Ok(None)` (dříve `Some("")`) — chybějící stamp už se nevyhodnotí jako
  odlišná registrace a most smyčka se nezalomí na první iteraci.
- `startup_registration.rs`: `ensure_hardware_bridge_core` používá tri-state
  `task_registration_verdict` (Present/Absent/Unverifiable) — čerstvý stroj
  může úlohu vytvořit; Absent při start-check hlásí chybu pro retry;
  Unverifiable zůstává fail-closed.

### Řetěz diagnózy (28. 11.)

- Instalátor 17.158.0 vrátil 42 s `ready=False ms=8318`, gate logy
  (`elevated=True validHost=True`) z setup.log; stamp + task XML zapsány
  16:49:22, ale most proces zmizel do 20 s a snapshot zůstal starý.
- `schtasks /Query` z neelevovaného shellu na SYSTEM úlohu = Access Denied —
  dřívější „bridge-task=False" byla neprůkazná (elevated query = úloha Ready).
- Kód: `read_registration` NotFound → `Some("")` → mismatch → break; k tomu
  path mismatch s/bez mezery.

### Ověření

- rustfmt čistý, clippy bez nových varování, readonly sonda exit 0.
- `build-test.ps1 -Force` 17.159.0: exit 0, checkpoint test-quick.

### Otevřené body

- Strict release 17.159.0 + instalace + finální ověření teploty/tray.
- Push/PR neprovedeny.
