# Spankyho Optimizer — aktuální stav

Sloučený stavový dokument. Kompletní historie verzí je v `CHANGELOG.md`.

## Živý stav

- **Live 5. 12. 2026 21:48:** Vydána a nainstalována verze **`17.272.0`** (zdroj **`17.273.0`**). Komplexní hloubková optimalizace (3-agentní swarm):
  1. **Výkon a prostředky:** zero-allocation PDH CPU peak, plochá arena procesových názvů + `.is_aligned()` v `native/Spanky.NativeCore/src/lib.rs`, oprava úniku `CompositionScopedBatch` v `MainWindow.Motion.cs`, úklid timeru/storyboardu/bitmapy/lens v `MainWindow.Lifecycle.cs`, odložení těžké fáze `IdlePrewarmService` (5,2 s), znovupoužití nacachovaného `AppWindow`/`HWND`.
  2. **AI Performance Engine (`Spanky.RuntimeHost`):** kompaktní atomický health zápis s fingerprintem a 60s heartbeatem, Schmitt-trigger hysteréze (`18 % / 24 % / 35 %`) + 45s post-game hold, 120min cooldown strukturálních blokací, zero-allocation `item_index`, adaptivní intervaly `smoothness.rs` a `fan_agent.rs` s metadata cache.
  3. **Automatický Power Plan (`Spankyho Performance`, C# + Rust):** dynamické `CPMINCORES` (`25 %` Idle / `50 %` Balanced / `100 %` Performance pro Zen 2 2×CCX), `PERFINCTHRESHOLD` (`35/20/10 %`), `PERFDECTHRESHOLD` (`12 %`), `PERFCHECK` (`30 ms` Idle), `PERFDECTIME` (`3` Balanced), `LATENCYHINTEPP` (`10`) a oprava neaplikované rampy při shodném EPP/Boost. Zachován jediný plán, bez trvalého EPP 0 a všechny 4 AC `Never` (`0x00000000`).
  - **Brána a instalace:** `RELEASE_OK total=173,79s` (end-to-end `286,64s`), instalátor `C8A5B0D371138EEF66C86A1FF78775DDBE3275ABDB7B53F13DF730A5F28CC7B9` (44,86 MB), `INSTALL_EXIT=0`, DLL/Core/RuntimeHost `17.272.0.0`, HKLM `17.272.0`, `NativeCore` 181/181 + clippy 0, `RuntimeHost` 37/37 + clippy 0, `CoreTests` 116/116, `QualityTests` 43/43.
  - **Měření po instalaci (`17.272.0`):** studený UI start `WS=206,75 MB` / `Priv=138,10 MB` / `Handles=1583` / `Threads=62`; teplý UI start `FirstWindowMs=574 ms` / `WS=225,28 MB` / `Priv=154,81 MB`; ustálený RuntimeHost user `WS=5,63 MB`, `Priv=2,07 MB`, `Handles=172`, `CPU_5s=0 ms`, elevated `WS=10,19 MB`, `Priv=10,60 MB`, `Handles=316`, `Threads=9`; `LastError=""`, všechny 4 AC `Never` = `0x00000000`.

- **Live 5. 12. 2026 21:27:** Vydána a nainstalována verze `17.271.0` — 4 opravy `AI System Runtime` (`split_executable` pro `System32\svchost.exe -k ...`, `MAX_QUIET_LOAD=18.0`, `MIN_RAM_BENEFIT_MIB=16.0`, rychlé `discover_one`).
- **Live 5. 12. 2026 21:12:** Vydána a nainstalována verze `17.270.0` — Liquid Glass GPU animace (`17.269.0`) a globální Liquid Glass polish všech sekcí.
- **Live 5. 12. 2026 20:44:** Vydána a nainstalována verze `17.268.0` — vycentrovaný horní Dark Glass dot-matrix updater pill a polish Přehledu.

## Hotovo

- Vydání `17.272.0` kompletně ověřeno a nainstalováno; `AGENTS.md` a `STATE.md` pročištěny od zastaralé historie a duplicit.
- Další bezpečný krok: sledovat v reálném provozu chování nového `AI System Runtime` (první A/B/A vítězství v tichém okně `<= 18 %`) a dynamického Power Planu při hraní a v klidu.

## WORK_PROGRESS

### 17.273.0 — po vydání a instalaci 17.272.0
- **Aktuální stav:** Zdroj na `17.273.0`, nainstalováno a ověřeno `17.272.0.0` (`INSTALL_EXIT=0`, SHA-256 `C8A5B0D3…F28CC7B9`).
- **Provedeno po instalaci `17.272.0`:**
  - Ověřen živý stav (`get-live-project-state.ps1 -AsJson`), verze binárek i HKLM, srovnávací měření UI a RuntimeHostu, 4× AC `Never` = `0x00000000`.
  - Optimalizovány a zmenšeny projektové `AGENTS.md`, `AGENT_RULES.md`, `STATE.md` a odstraněny zastaralé říjnové plány v `docs/superpowers/plans/`.
- **Otevřeno:** připraveno na další funkční, bezpečnostní nebo výkonnostní úkoly (Debloater až nakonec).
