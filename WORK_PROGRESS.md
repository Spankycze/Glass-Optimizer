## 17.161.0 - 28. 11. 2026, full_path NUL fix: bridge plně funkční

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 večer:
  Source `17.161.0`, VerifiedRelease/Installed `17.160.0`. Větev
  `publish/17.2.0-production`, push/PR neprovedeny.

### Kořenový bug (nalezen díky lifecycle diagnostice)

- `hardware_bridge.rs full_path`: vstup pro `GetFullPathNameW` bez NUL
  terminátoru → API četlo za buffer → expected registrační stamp obsahoval
  odpad z haldy (log: `...RuntimeHost.exe??`) → `registration_matches`
  nikdy neuspěl → most se lákal na první iteraci (exit 0, žádný snapshot).
  Oprava: `encode_wide().chain(Some(0))` (kódovací konvence projektu).
- Všechny ostatní `encode_wide().collect()` v crate zkontrolovány:
  `paths_equal_ignore_case` bezpečné (CompareStringOrdinal wrapper přenáší
  délky), `process_runner` terminátor má.

### Řetěz ověření (SYSTEM context)

- SYSTEM diag úloha (dočasná, po použití odstraněná) + `SPANKY_PERF_LOG=1`:
  před opravou expected stamp `...exe??`; po opravě READY s čistým stampem,
  žádný LOOP_BREAK, proces žil a psal.
- Snapshot z mostu 17.161: fresh (25 s), `CpuTempC=53.4`,
  `CPU Core (Tctl/Tdie)`, `PackagePowerW=55.4` —PawnIO čtení funguje.
- Clippy čistý, readonly sonda exit 0.

### Otevřené body

- Strict release 17.161.0 + instalace; provisioning přepíše stamp na
  `17.161.0|PF exe` a most poběží trvale. Ověřit `Healthy:true` a tray.
- Push/PR neprovedeny.
