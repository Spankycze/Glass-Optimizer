# Spankyho Optimizer — aktuální stav

Sloučený stavový dokument. Kompletní historie verzí je v `CHANGELOG.md`.

## Živý stav

- **Live 11. 12. 2026 00:50:** Vydána a nainstalována verze **`17.352.0`** (zdroj **`17.353.0`**). Všechny zbývající cíle >=30 napříč pásmy 150-299 (179 souborů, jedna vlna; pásma 150-199: 103, 200-249: 52, 250-299: 24): member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů. Guard jehly přesměrovány o nové helpery: QualityTests reviewed sync řádek na AiPowerTelemetryEvidenceSmoke.Phases2.Phases.cs, GetAwaiter baseline na DnsProfileService.Part02.Phases.Phases.cs a knownDebt Process.Start na WindowsActions.Phases2.cs. V pásmech 150-299 zbývá 0 cílů s metodou >=30 řádků (ověřeno band30.py; pásmo 300+ drží jen generovaná DnsBenchmarkCatalog tabulka). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů).
  - **Brána a instalace:** `RELEASE_OK total=104,49s`, `RELEASE_END_TO_END elapsed=138,67s`, instalátor `0D64EC7ABF13645182ABD2980D72865C175A84075E14E5A7C5BD1DF92F6161EF` (`45,17 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.352.0.0`, HKLM `17.352.0`.

- **Live 11. 12. 2026 00:21:** Vydána a nainstalována verze **`17.351.0`** (zdroj **`17.352.0`**). Všechny zbývající cíle >=40 napříč pásmy 150-299 (127 souborů, jedna vlna; pásma 150-199: 66, 200-249: 49, 250-299: 12): member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů. Guard jehly přesměrovány o nové helpery: QualityTests reviewed sync řádek entered.Wait a GetAwaiter baseline přesunuty na HardwareTelemetryBridgeService.Phases.cs, knownDebt Process.Start přesunut na GTweakMaintenanceService.Phases2.cs. V pásmech 150-299 zbývá 0 cílů s metodou >=40 řádků (ověřeno band40.py; pásmo 300+ drží jen generovaná DnsBenchmarkCatalog tabulka). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů).
  - **Brána a instalace:** `RELEASE_OK total=119,17s`, `RELEASE_END_TO_END elapsed=154,26s`, instalátor `51C1D8C218BE70F1678FD7A86FB511F417502AC8674E6A2050421B17F7444E10` (`45,15 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.351.0.0`, HKLM `17.351.0`.

- **Live 10. 12. 2026 23:58:** Vydána a nainstalována verze **`17.350.0`** (zdroj **`17.351.0`**). Všechny zbývající cíle >=50 napříč pásmy 150-299 (132 souborů, jedna vlna; pásma 150-199: 77, 200-249: 34, 250-299: 21): member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů. V pásmech 150-299 zbývá 0 cílů s metodou >=50 řádků (ověřeno band50.py; pásmo 300+ drží jen generovaná DnsBenchmarkCatalog tabulka). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů).
  - **Brána a instalace:** `RELEASE_OK total=139,86s`, `RELEASE_END_TO_END elapsed=178,66s`, instalátor `CC2DAE31F5B75EE6A71B79D59B9796B2F7115ADFA48A99CFDCE61F5FAD80A6FE` (`45,14 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.350.0.0`, HKLM `17.350.0`.

## WORK_PROGRESS

### 17.353.0 — po vlně >=30 napříč pásmy 150-299 (17.352.0)
- **Aktuální stav:** Zdroj na `17.353.0`, ověřený release `17.352.0` nainstalován (`INSTALL_EXIT=0`, `17.352.0.0`).
- **Provedeno v `17.352.0`:**
  - Rozloženo 179 souborů s největší metodou >=30 řádků v pásmech 150-299 beze změny chování ani veřejných exportů (member/phase helpery, handled návraty, stavové objekty; QualityTests piny a knownDebt přesměrovány o nové helpery).
- **Otevřeno:** pásma 150-299: 0 cílů s metodou >=30 řádků (ověřeno `band30.py`); v 300+ zůstává jen generovaná `DnsBenchmarkCatalog.generated.cs`. Další práh dle zadání uživatele.
