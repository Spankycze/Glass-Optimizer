# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno po instalaci 28. 11. 2026 večer: Source `17.164.0` (auto-bump),
  VerifiedRelease/Installed `17.163.0.0` (`VERIFIED_CHECKPOINT_DESKTOP_HASH`).
  Větev `publish/17.2.0-production`, push/PR neprovedeny.

## Stav: hlášené problémy uživatele (tray) vyřešeny a ověřeny na živém systému

- **Tray hover popup se zavírá po odjetí myši** — kořen: Rust host měl
  `NIN_POPUPOPEN/NIN_POPUPCLOSE` = 0x0404/0x0405, ale shell (shellapi.h) posílá
  `WM_USER + 6 / + 7` (0x0406/0x0407). C# servis měl hodnoty správně.
  Ověřeno smoke testem na instalovaném 17.163.0: 0x0406 → popup visible,
  0x0407 → `FAN_HOVER_HIDE_OK=True`. Vizuální potvrzení uživatelem pending.
- **Teplota CPU v trayi funguje**: bridge (SYSTEM, `--hardware-telemetry-bridge`)
  běží a píše fresh snapshot (age 0–2 s, `CpuTempC≈56 °C` přes PawnIO); agent
  `Healthy=True, CpuTempC=56.4, AiMode=Performance` (bylo `SensorFallback`).
- **Provisioning exit 0** (`ready=True ms=387`) — freshness telemetrie přešla
  na OS mtime souborů (`SnapshotReadCache.LastWriteUtc` / Rust reader
  `write_utc`), protože **host procesy pozorují SystemTime s per-process
  posunem** (měřeno: konstantní offset ≈ 16h37–41m, koreluje s uptime
  v okamžiku startu procesu; příčina neznámá, freshness na ní již nezávisí).

## Opravný řetěz přes releasy 17.156→17.163 (lokální commity, bez push)

1. 17.156: host = Windows GUI subsystém (konzolové okno zmizelo, PE=2).
2. 17.157: provisioning do `Program.Main` před WinUI (12 s timeout instalátoru);
   verdict tri-state (Absent → vytvoření úlohy; Unverifiable fail-closed);
   gate/provision logy do modulu `setup` (INFO hot hardware modulů se zahazuje).
3. 17.158: PawnIO moduly (`AMDFamily17`, `IntelMSR`, `LpcIO`) v payloadu;
   HRESULT size-probe fix (`current_user_sid`).
4. 17.159: `full_path` NUL terminátor (GetFullPathNameW četl za bufferem,
   expected stamp měl odpad → most se lákal na první iteraci);
   `read_registration` NotFound → None; cesta bridge dat bez mezery
   (`SpankyhoOptimizer\HardwareBridge`) zarovnána s managed čtečkou.
5. 17.160–17.162: lifecycle diagnostika (READY/LOOP_BREAK/MISMATCH/STOPPED →
   setup), mtime freshness (C# i Rust).
6. 17.163: NIN konstanty podle SDK (0x0406/0x0407).

## Další krok

- Vizuální potvrzení uživatelem: popup se zavírá po odjetí myši.
- Push/PR jen po výslovném požadavku. Nová práce vychází ze zdroje `17.164.0`.

## Neměnit

- Čtyři AC `Never`, živý power plán (EPP 12, CoreMin 25 — obnoveno po
  schválení), registry/služby/NIC/DNS/MTU/RSS/TCP, firewall, drivery,
  browsery ani RAM cleanup. Žádné nové diagnostiky v UI (bridge lifecycle
  logy jsou interní evidence v `setup.log`, ne UI).
- CoreTests 9 zdrojů/116 testů; QualityTests 43. Žádné destruktivní Git
  operace.
- Devtools `test-fan-tray-hover.ps1` není v release bráně — chyby NIN
  konstant nezachytí; při změně tray kontraktu spustit manuálně.
