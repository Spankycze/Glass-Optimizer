# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~06:57 (live gate, Spankyvole):
- **Zdroj 17.48.0** (cyklus otevřela souběžná relace, `Directory.Build.props` je dirty),
  **ověřené vydání 17.47.0**, **instalováno 17.47.0.0**
  (`VERIFIED_CHECKPOINT_DESKTOP_HASH`, `DesktopInstallerCount=1`, installer SHA
  `248E57C5026791B496E2306F243DBA51AE55FB1F9ADC4880A1F42270DFEFC755`, `INSTALLER_EXIT=0`,
  `APP_DLL_FILEVERSION=17.47.0.0`, `EXE=17.47.0+fe62aaa`, `UNINSTALL=17.47.0`,
  native DLL v Program Files `3352C110E3813CD2521282FC33B5B3172E3B66218ED4FF571D442C420BB60BC8`).
- **Dávka 33 = vydání 17.47.0**, commit `fe62aaa` (jen `lib.rs` + `CHANGELOG.md`):
  `GetSystemFirmwareTable` značkují poskytovatele big-endian, takže `from_le_bytes(*b"RSMB")`
  vrátil `0x424D5352` a odpověď 0 bez chyby. Inventura DIMM přes SMBIOS tak od vydání exportu
  nikdy nevzešla a hardware identity se kvůli neúplnosti přestala ukládat. Po opravě
  (jeden řádek, ABI `0x000D2500` beze změny) jsou `R` řádky bajtově shodné s nezávislým
  parserem za 0,018 ms a cache funguje: `HARDWARE_IDENTITY_PERSISTENT_HIT ms=36`.
- Dál: read-path je vyčerpán. Úplná inventura externích nástrojů po dávce 32 a důvod u každého
  zbývajícího čtení je v project auto-memory
  (`C:\Users\spnka\.qoder\projects\V--ChatGPT-Projects-Spankyho-Optimizer\memory\project-rust-port-scope.md`,
  odstavec „Audit čtenářských kandidátů“). Zbytek je buď validátor mutací, text pro UI,
  zamítnutý (lokalizovaný výstup `netsh`, `powercfg /aliases` mimo registry,
  `fsutil 8dot3name` s elevací), nebo cizí práce. Pokračovat lze jen dávkou C (mutace) —
  ta vyžaduje výslovný souhlas.
- Bránu pouštět pod `pwsh` a bez `| tail` (maskuje návratový kód).
  `native-dll-system32-guard.ps1` je od této dávky funkční i pod 5.1.
- Souběžná cizí práce: `WindowsActions.Part02.cs` (MMAgent refactor), `SystemInfoService.cs`
  a `ServiceCatalogService.cs` mají v pracovním stromu cizí hunks. Commit `fe62aaa` stal
  pouze `lib.rs` a `CHANGELOG.md`; `Directory.Build.props` s 17.48.0 od jiné relace zůstal
  necommitnutý.
- Neměnit: čtyři `Never` hodnoty time-off plánu, `src/SpankyhoOptimizer.Core/Contracts.cs`,
  `MainWindow.Workloads.cs`, ~173 souborů cizí dirty práce ve `Services/`, 9/116 allowlist
  CoreTests a 43/43 QualityTests, striktní brány. Debloater/GTweak až úplně nakonec.
