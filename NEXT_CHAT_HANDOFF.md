# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 podvečer:
  Source `17.157.0`, VerifiedRelease/Installed `17.156.0`. Větev
  `publish/17.2.0-production`, push/PR neprovedeny.

## Nejnovější (bridge provisioning)

- Instalátor 17.156.0 vrátil 42: provisioning stále neprošel. Diagnostika
  ukázala DVA bugy: (1) cesta pro nahrazení vyžadovala ověření EXISTUJÍCÍ
  úlohy — `TaskRegistrationVerdict` nově umožňuje vytvoření při ověřené
  neexistenci (Absent), Unverifiable zůstává fail-closed; (2) INFO diagnostika
  hot hardware modulů se zahazovala (`ShouldLogModule`) — gate/provision logy
  teď jdou do modulu `setup` a byly ověřeny dev-elevated testem.
- 17.156.0 přinesla: host jako Windows GUI subsystém (konzolové okno zmizelo,
  PE subsystem=2 ověřeno na instalovaném exe) a provisioning v `Program.Main`
  před WinUI startem.
- Živý plán obnoven po povolení uživatele: EPP AC=12, CoreParkMin=25, čtyři
  AC timeouty 0 (Never) — read-back ověřen; incident uzavřen.

## Další krok

- Strict release 17.157.0 + instalace: ověřit exit 0, bridge úlohu
  (`SpankyhoOptimizer-HardwareTelemetryBridge`), gate logy v setup.log.
- Push/PR jen po výslovném požadavku.

## Neměnit

- Čtyři AC `Never`, živý power plán (EPP 12, CoreMin 25 — OPRAVENO),
  registry/služby/NIC/DNS/MTU/RSS/TCP, firewall, drivery, browsery ani RAM
  cleanup. Žádné nové diagnostiky v UI (provisioning logy jsou interní
  validační evidence, ne UI).
- CoreTests 9 zdrojů/116 testů; QualityTests 43. Žádné destruktivní Git
  operace.
