## 17.162.0 - 28. 11. 2026, mtime freshness: provisioning i tray teplota

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 večer:
  Source `17.162.0`, VerifiedRelease/Installed `17.161.0`. Větev
  `publish/17.2.0-production`, push/PR neprovedeny.

### Poslední změny

- Freshness telemetrie přešla na mtime souborů: C# `TryReadFreshCore` používá
  `SnapshotReadCache.LastWriteUtc`, Rust `try_read_fresh` porovnává mtime
  snapshotu vůči zdravotnímu JSON agenta („now" marker). Host procesy
  pozorují SystemTime s per-process posunem (= uptime v okamžiku startu,
  měřeno −16h41m u mostu), takže porovnání `UpdatedUtc` vs. vlastních hodin
  nikdy neprošlo.
- `HardwareTelemetrySnapshotReadCache`: vystaven `LastWriteUtc` (mtime).
- Bridge lifecycle diagnostika (READY/LOOP_BREAK/MISMATCH/STOPPED → setup).

### Řetěz ověření

- SYSTEM staging test: most 17.161 s opraveným `full_path` žil a psal
  fresh snapshot (`CpuTempC=53.4–58.0` přes PawnIO).
- Po instalaci 17.161: most běží (PID 3396) a píše snapshot (age 1–2 s),
  provisioning zatím exit 42 (freshness) — opraveno mtime freshness.
- `build-test.ps1 -Force` 17.162.0: exit 0, checkpoint test-quick.

### Otevřené body

- Strict release 17.162.0 + instalace; ověřit exit 0 provisioning, agent
  `CpuTempC` z mostu, `Healthy:true`, tray bez varování.
- Push/PR neprovedeny.
