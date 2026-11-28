## 17.163.0 - 28. 11. 2026, tray/teplota ŘEŠENY: bridge plně funkční na živém systému

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 večer:
  Source `17.163.0`, VerifiedRelease/Installed `17.162.0`. Větev
  `publish/17.2.0-production`, push/PR neprovedeny.

### Výsledek (uživatelovo hlášení: tray varování, visící popup, žádná teplota)

- **Instalátor 17.162.0 exit 0** — provisioning poprvé prošel (`ready=True ms=387`,
  mtime freshness).
- **Bridge běží** (SYSTEM proces, READY, žádný LOOP_BREAK) a píše **fresh snapshot
  (age 0–2 s) s `CpuTempC≈56 °C`** přes PawnIO (AMDFamily17).
- **Agent: `Healthy=True, CpuTempC=56.4, AiMode=Performance`** (předtím
  `SensorFallback` s `CpuTempC=null`) — tray má data, popup se nezasekává.

### Opravný řetěz přes tři releasy (17.156→17.162)

1. 17.156: host = Windows GUI subsystém (žádné konzolové okno).
2. 17.157: provisioning do `Program.Main` před WinUI; verdict tri-state.
3. 17.158: PawnIO moduly v payloadu; HRESULT size-probe fix.
4. 17.159–17.161: `full_path` NUL terminátor (GetFullPathNameW četl za bufferem,
   expected stamp měl odpad z haldy `exe??`), `read_registration` NotFound → None,
   cesta bridge dat bez mezery (z ROCHE zarovnání s managed čtečkou), lifecycle
   diagnostika do `setup`.
5. 17.162: freshness přes OS mtime souborů (host procesy pozorují SystemTime
   s per-process posunem = uptime v okamžiku startu — měřeno; embedovaný
   `UpdatedUtc` jen informativní).

### Otevřené body

- Pozorovaný per-process posun SystemTime v host procesech (ne příčina zásahu,
  freshness je od ní nezávislá) — pokud se objeví jinde, diagnostika zůstává.
- Push/PR neprovedeny.
