# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~06:05 (live gate, Spankyvole):
- **Zdroj 17.46.0**, **ověřené vydání 17.45.0**, **instalováno 17.45.0.0**
  (`VERIFIED_CHECKPOINT_DESKTOP_HASH`, `DesktopInstallerCount=1`, installer SHA
  `A1EC5A2F9EEB8CEAA415C581B40536E7515EED648B6C57AF2B92B1B1DD6B39FA`, `INSTALLER_EXIT=0`,
  native DLL v Program Files `27C3A9A3025B591C3E56129935B2AB2C7A90FD4973F2458F700A03FC622C4173`).
- **Dávka 31 = vydání 17.45.0**: commity `e63ca48` (nativní čtení odpojených zařízení + oprava
  regexu) a `9fc3a86` (BOM a UTF-8 čtení guardů). Měření a odůvodnění v `WORK_PROGRESS.md`,
  uživatelsky texty v `CHANGELOG.md`.
- Další krok, Dávka 32: v `HardwareTelemetryBridgeService.Snapshot.cs:107,175` nahradit
  periodický `schtasks /Query /TN … /FO LIST` existujícím `spanky_get_task_inventory_utf8`
  nebo cíleným čtením; pak `powercfg /qh` + `/aliases` a `fsutil` čtení
  v `StorageOptimizationService.cs:89-93`.
- Bránu pouštět bez `| tail` — maskuje návratový kód. Pod `pwsh` i `powershell` je teď shodná.
- Neměnit: čtyři `Never` hodnoty time-off plánu, `src/SpankyhoOptimizer.Core/Contracts.cs`,
  `MainWindow.Workloads.cs`, ~173 souborů cizí dirty práce ve `Services/`, 9/116 allowlist
  CoreTests a 43/43 QualityTests, striktní brány.
