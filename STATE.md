# Spankyho Optimizer — aktuální stav

Sloučený stavový dokument. Kompletní historie verzí je v `CHANGELOG.md`.

## Živý stav

- **Live 11. 12. 2026 00:21:** Vydána a nainstalována verze **`17.351.0`** (zdroj **`17.352.0`**). Všechny zbývající cíle >=40 napříč pásmy 150-299 (127 souborů, jedna vlna; pásma 150-199: 66, 200-249: 49, 250-299: 12): member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů. Guard jehly přesměrovány o nové helpery: QualityTests reviewed sync řádek entered.Wait a GetAwaiter baseline přesunuty na HardwareTelemetryBridgeService.Phases.cs, knownDebt Process.Start přesunut na GTweakMaintenanceService.Phases2.cs. V pásmech 150-299 zbývá 0 cílů s metodou >=40 řádků (ověřeno band40.py; pásmo 300+ drží jen generovaná DnsBenchmarkCatalog tabulka). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů).
  - **Brána a instalace:** `RELEASE_OK total=119,17s`, `RELEASE_END_TO_END elapsed=154,26s`, instalátor `51C1D8C218BE70F1678FD7A86FB511F417502AC8674E6A2050421B17F7444E10` (`45,15 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.351.0.0`, HKLM `17.351.0`.

- **Live 10. 12. 2026 23:58:** Vydána a nainstalována verze **`17.350.0`** (zdroj **`17.351.0`**). Všechny zbývající cíle >=50 napříč pásmy 150-299 (132 souborů, jedna vlna; pásma 150-199: 77, 200-249: 34, 250-299: 21): member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů. V pásmech 150-299 zbývá 0 cílů s metodou >=50 řádků (ověřeno band50.py; pásmo 300+ drží jen generovaná DnsBenchmarkCatalog tabulka). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů).
  - **Brána a instalace:** `RELEASE_OK total=139,86s`, `RELEASE_END_TO_END elapsed=178,66s`, instalátor `CC2DAE31F5B75EE6A71B79D59B9796B2F7115ADFA48A99CFDCE61F5FAD80A6FE` (`45,14 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.350.0.0`, HKLM `17.350.0`.

- **Live 10. 12. 2026 23:29:** Vydána a nainstalována verze **`17.349.0`** (zdroj **`17.350.0`**). Všechny zbývající cíle >=60 napříč pásmy 150-299 (92 souborů, jedna vlna; pásma 150-199: 42, 200-249: 32, 250-299: 18): member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů a odstranění osiřelých docblocků po dříve přesunutých metodách (RustNativeCore.Probes.PowerTasks). Guard jehly přesměrovány o nové helpery: QualityTests reviewed sync řádek ready.Wait přesunut na FanTrayIconService.Phases.cs, baseline DnsBenchmarkService přesunut na .Phases.cs (4 výskyty) a knownDebt Process.Start doplněn o ContextMenuNativeActions.Phases.cs. V pásmech 150-299 zbývá 0 cílů s metodou >=60 řádků (ověřeno band60.py; pásmo 300+ drží jen generovaná DnsBenchmarkCatalog tabulka). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů).
  - **Brána a instalace:** `RELEASE_OK total=106,37s`, `RELEASE_END_TO_END elapsed=139,72s`, instalátor `614E0F250551D73534FE995E48A52B1F7736651536A7393D4E5B6BC16984C057` (`45,13 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.349.0.0`, HKLM `17.349.0`.

## WORK_PROGRESS

### 17.352.0 — po vlně >=40 napříč pásmy 150-299 (17.351.0)
- **Aktuální stav:** Zdroj na `17.352.0`, ověřený release `17.351.0` nainstalován (`INSTALL_EXIT=0`, `17.351.0.0`).
- **Provedeno v `17.351.0`:**
  - Rozloženo 127 souborů s největší metodou >=40 řádků v pásmech 150-299 beze změny chování ani veřejných exportů (member/phase helpery, handled návraty, stavové objekty; QualityTests piny a knownDebt přesměrovány o nové helpery).
- **Otevřeno:** pásma 150-299: 0 cílů s metodou >=40 řádků (ověřeno `band40.py`); v 300+ zůstává jen generovaná `DnsBenchmarkCatalog.generated.cs`. Další práh dle zadání uživatele.
