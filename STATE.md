# Spankyho Optimizer — aktuální stav

Sloučený stavový dokument. Kompletní historie verzí je v `CHANGELOG.md`.

## Živý stav

- **Live 10. 12. 2026 23:58:** Vydána a nainstalována verze **`17.350.0`** (zdroj **`17.351.0`**). Všechny zbývající cíle >=50 napříč pásmy 150-299 (132 souborů, jedna vlna; pásma 150-199: 77, 200-249: 34, 250-299: 21): member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů. V pásmech 150-299 zbývá 0 cílů s metodou >=50 řádků (ověřeno band50.py; pásmo 300+ drží jen generovaná DnsBenchmarkCatalog tabulka). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů).
  - **Brána a instalace:** `RELEASE_OK total=139,86s`, `RELEASE_END_TO_END elapsed=178,66s`, instalátor `CC2DAE31F5B75EE6A71B79D59B9796B2F7115ADFA48A99CFDCE61F5FAD80A6FE` (`45,14 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.350.0.0`, HKLM `17.350.0`.

- **Live 10. 12. 2026 23:29:** Vydána a nainstalována verze **`17.349.0`** (zdroj **`17.350.0`**). Všechny zbývající cíle >=60 napříč pásmy 150-299 (92 souborů, jedna vlna; pásma 150-199: 42, 200-249: 32, 250-299: 18): member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů a odstranění osiřelých docblocků po dříve přesunutých metodách (RustNativeCore.Probes.PowerTasks). Guard jehly přesměrovány o nové helpery: QualityTests reviewed sync řádek ready.Wait přesunut na FanTrayIconService.Phases.cs, baseline DnsBenchmarkService přesunut na .Phases.cs (4 výskyty) a knownDebt Process.Start doplněn o ContextMenuNativeActions.Phases.cs. V pásmech 150-299 zbývá 0 cílů s metodou >=60 řádků (ověřeno band60.py; pásmo 300+ drží jen generovaná DnsBenchmarkCatalog tabulka). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů).
  - **Brána a instalace:** `RELEASE_OK total=106,37s`, `RELEASE_END_TO_END elapsed=139,72s`, instalátor `614E0F250551D73534FE995E48A52B1F7736651536A7393D4E5B6BC16984C057` (`45,13 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.349.0.0`, HKLM `17.349.0`.

- **Live 10. 12. 2026 22:19:** Vydána a nainstalována verze **`17.348.0`** (zdroj **`17.349.0`**). Všechny zbývající cíle >=70 napříč pásmy 150-299 (74 souborů, jedna vlna; pásma 150-199: 38, 200-249: 21, 250-299: 15): member/phase helpery, handled návraty a stavové objekty (mj. přesun celé vnořené třídy SampleProcessLoadState do vlastního souboru AdaptivePowerRuntimeService.Tick.State, rozdělení fault-case smoků GTweakPortCatalog na fáze A/B, extrakce try těl CLI smoků do helperů). Guard oprava: coverage guard UI bundle v build-release.ps1 nyní rekurzivně (4 kola) sleduje helpery volané přes await i návratové typy Task/Task<bool>. V pásmech 150-299 zbývá 0 cílů s metodou >=70 řádků (ověřeno band70.py; pásmo 300+ drží jen generovaná DnsBenchmarkCatalog tabulka). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů).
  - **Brána a instalace:** `RELEASE_OK total=105,77s`, `RELEASE_END_TO_END elapsed=135,87s`, instalátor `CA036B403DBBA6636BF6AA6B9CF49C6999A316004178C3753F919706C9357A0C` (`45,12 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.348.0.0`, HKLM `17.348.0`.

## WORK_PROGRESS

### 17.351.0 — po vlně >=50 napříč pásmy 150-299 (17.350.0)
- **Aktuální stav:** Zdroj na `17.351.0`, ověřený release `17.350.0` nainstalován (`INSTALL_EXIT=0`, `17.350.0.0`).
- **Provedeno v `17.350.0`:**
  - Rozloženo 132 souborů s největší metodou >=50 řádků v pásmech 150-299 beze změny chování ani veřejných exportů (member/phase helpery, handled návraty, stavové objekty).
- **Otevřeno:** pásma 150-299: 0 cílů s metodou >=50 řádků (ověřeno `band50.py`); v 300+ zůstává jen generovaná `DnsBenchmarkCatalog.generated.cs`. Další práh dle zadání uživatele.
