## 17.157.0 - 28. 11. 2026, bridge provisioning verdict + observability

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 podvečer:
  Source `17.157.0`, VerifiedRelease/Installed `17.156.0` (GUI subsystém OK,
  žádné konzolové okno; instalátor 17.156.0 vrátil 42 — provisioning).
- Větev `publish/17.2.0-production`; push/PR neprovedeny.

### Poslední změny

- `HardwareTelemetryBridgeService.Snapshot.cs`: nový `TaskRegistrationVerdict`
  (Present/Absent/Unverifiable) z `spanky_get_task_state` + schtasks fallback.
  Jistě neexistující úloha (čerstvý stroj) smí být vytvořena; Unverifiable
  zůstává fail-closed. Původní kód pletl Absent s Unverifiable, takže vytvoření
  bridge úlohy bylo nemožné.
- Observabilita provisioning: gate loguje `elevated/validHost/exists/path`,
  `Program.Main` loguje `base/ready/ms` — modul `setup` (INFO hot hardware
  modulů se zahazuje; proto byly předchozí selhání neviditelné).
- (17.156.0: `windows_subsystem = "windows"` v main.rs; provisioning přesunut
  do `Program.Main` před WinUI start kvůli 12s timeoutu instalátoru.)

### Ověření

- Diagnostika: pwsh sonda brány (elevated) = všechny vstupy TRUE; elevated
  mkdir do `Program Files\...\HardwareBridge` = OK. Aplikační child ale
  selhával tiše — vyřešeno logováním do `setup`.
- Dev-elevated test: gate i provision logy viditelné
  (`elevated=True validHost=False` pro dev cestu, `ms=8210`), exit 42 správně.
- `build-test.ps1 -Force` 17.157.0: exit 0, checkpoint test-quick.

### Otevřené body

- Strict release 17.157.0 + instalace: ověřit exit 0, vytvořenou bridge úlohu,
  gate logy z elevation dítěte instalátoru.
- Push/PR neprovedeny.
