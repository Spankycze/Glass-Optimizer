# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~06:40 (live gate, Spankyvole):
- **Zdroj 17.47.0**, **ověřené vydání 17.46.0**, **instalováno 17.46.0.0**
  (`VERIFIED_CHECKPOINT_DESKTOP_HASH`, `DesktopInstallerCount=1`, installer SHA
  `CAFAD6A68CB6F7D0F248A067515195ADB4FBF358A8E6588D1A24180499626016`, `INSTALLER_EXIT=0`,
  native DLL v Program Files `A8D5B5F67DC31B563FBB3DA140B9D9A3205604E493F3266E374122524C653250`).
- **Dávka 32 = vydání 17.46.0**, commit `bb827af`: sondu úložiště nově dělá jen
  `8dot3name` procesově (TRIM + last-access nativně, ABI `0x000D2500`) a AC index power
  nastavení se čte nativně s powercfg fallbackem. Měření: `USB_SELECTIVE_SUSPEND_SMOKE_OK`
  38/39/42 ms → 11 ms při shodné hodnotě. Detaily a zamítnuté cíle v `WORK_PROGRESS.md`,
  texty pro uživatele v `CHANGELOG.md` sekce `17.46.0`.
- Dál: read-path kandidáti docházejí. Zbytek je buď zamítnutý (lokalizovaný výstup
  `netsh`, `powercfg /aliases` mimo registry, `fsutil 8dot3name` s elevací), nebo
  cizí práce. Pokračovat lze jen dávkou C (mutace) — ta vyžaduje výslovný souhlas.
- Bránu pouštět pod `pwsh` a bez `| tail` (maskuje návratový kód).
  `native-dll-system32-guard.ps1` je od této dávky funkční i pod 5.1.
- Souběžná cizí práce: `WindowsActions.Part02.cs` má v pracovním stromu MMAgent refactor
  jiné relace. Do commitu `bb827af` šly jen moje hunks; snapshot cizí práce je
  `artifacts/.cache/b32_wa_themsmine.cs` a v pracovním stromu zůstal nedotčený.
- Neměnit: čtyři `Never` hodnoty time-off plánu, `src/SpankyhoOptimizer.Core/Contracts.cs`,
  `MainWindow.Workloads.cs`, ~173 souborů cizí dirty práce ve `Services/`, 9/116 allowlist
  CoreTests a 43/43 QualityTests, striktní brány. Debloater/GTweak až úplně nakonec.
