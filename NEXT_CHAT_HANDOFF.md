# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~06:25 (Spankyvole):
- **Zdroj 17.46.0**, **ověřené vydání 17.45.0**, **instalováno 17.45.0.0**
  (live gate `get-live-project-state.ps1 -AsJson`; po dokončení brány a instalace doplnit nové
  hodnoty a SHA).
- **Dávka 32 (read-path) je v kódu**: nový export `spanky_try_read_last_access_mode`
  (ABI `0x000D2500`), `StorageOptimizationService` čte TRIM + last-access nativně s fsutil
  fallbackem, AC index power nastavení (`GetUsbSelectiveSuspendDisabledAsync`,
  `VerifyCurrentPowerOptionAsync`) se čte přes `spanky_read_ac_power_value_index` s
  powercfg fallbackem. Měření, parita a zamítnuté cíle jsou v `WORK_PROGRESS.md`,
  texty pro uživatele v `CHANGELOG.md` sekce `17.46.0`.
- Další krok: `build-release.ps1` (bez `| tail`, maskuje návratový kód), pak SHA ověřená
  `--silent-install` instalace a kontrola `APP_DLL_FILEVERSION` + HKLM + native DLL v
  Program Files, nakonec zápis vydání do obou dokumentů.
- Poznámka ke souběžné práci: `WindowsActions.Part02.cs` má v pracovním stromu cizí MMAgent
  refactor. Do commitu šly jen moje hunks; cizí zůstaly nedotčené. Při další práci
  v tomto souboru počítat s tím, že není čistý.
- Neměnit: čtyři `Never` hodnoty time-off plánu, `src/SpankyhoOptimizer.Core/Contracts.cs`,
  `MainWindow.Workloads.cs`, ~173 souborů cizí dirty práce ve `Services/`, 9/116 allowlist
  CoreTests a 43/43 QualityTests, striktní brány. Debloater/GTweak až úplně nakonec,
  Dávka C (mutace) vyžaduje výslovný souhlas.
