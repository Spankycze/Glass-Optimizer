# Next chat handoff

## Živý stav (22. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson`)

- Source `17.76.0`, VerifiedRelease `17.75.0`, Installed `17.75.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,93 MB, SHA256
  `9523D5298425E70F4BA3DC63323FE99EB8A614C3D355100D905DC81DF07936D9`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`,
  667 648 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer`. Runtime ABI `0x000D2F00`,
  `RuntimePolicyAbi` `0x000D1900`, crate 13.9.0.
- Commity: `8df1a5e` (dávka 70, port), `f506dc8` (dávka 71, návrat),
  záznam vydání je další commit.

## Dávka 71 (náprava, vydáno jako 17.75.0)

- Port z dávky 70 (`StopProcessesAsync` → jeden davkový
  `spanky_get_named_process_ids_utf8`) byl postavený na měření se čtyřmi
  jmény. Výrobních je deset definic a žádná nemá víc než dvě jména, proto
  nové měření (9 kol, zahřátá hinta, minimum, parita PID 0 rozdílů):
  **0,80–0,86×** ztráta pro dvě běžící jména, 1,76× jen při čtyřech,
  1,04× jen při 83 PIDů jednoho jména. Allokace sice 16 272 → 856 B, to ale
  časovou ztrátu neospravedlní.
- Bez shody je to horší: prázdný výsledek exportu je jeden byte `\n`, jehož
  velikostní dotaz vrací `-1` = sentinel „žádný verdikt“ ⇒ u neběžící apky
  by se zaplatil snapshot i managed fallback.
- `BackgroundActivityService.cs` je obsahově zpět na blobu `8df1a5e~1`,
  včetně odstranění helperů `StopOneProcess` / `StopOneProcessById`.

## Další krok

- Read strana portu je vyčerpaná (dávky 68 zdroj, 69 produkční časy,
  71 davkové procesy). Pokračovat má smysl jen na uživatelsky zadaném cíli
  (UI, mutace, Debloater až úplně nakonec), ne dalším měřením stejné třídy.

## poučení pro měření

- A/B sonda musí brát tvary vstupů z výrobní tabulky (počty jmen, počty
  řádků), ne z volitelné sondy; rozdíl N=2 proti N=4 zde otočil verdikt.
- `build-release.ps1` pouze přes `pwsh` 7. Pod `powershell.exe` 5.1 selže na
  `[Convert]::FromHexString` v `Verify-OptimizerReleaseArtifactManifest.ps1`
  a nevznikne žádný instalátor.

## Neměnit

- `PowerPlanGuardService.BuildGuardScript` — čtyři `call :ensure` na
  `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`, `SUB_SLEEP STANDBYIDLE 0`,
  `SUB_SLEEP HIBERNATEIDLE 0` a stejné čtyři v `PerformanceProfilesService`.
- `src/SpankyhoOptimizer.Core/Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`,
  `WindowsModernizerService.Part03.cs`.
- `tools/CoreTests/CoreTests.csproj`: 9 zdrojů, 116 testů (24 v bráně,
  92 cíleně), QualityTests 43 zvlášť. Přidávat testy ani starou 3 372-case
  sadu nespouštět.
- Žádná nová diagnostická UI, žádné živé změny NIC/DNS/registru/driverů,
  žádný restart Windows, Chrome, Firefox ani RuntimeHostů mimo instalátor.

## Postup cyklu

Změna → cílený důkaz (sonda na `src/.../Native/*.dll` pod `pwsh`, tvary
vstupů z výrobních dat) → blok CHANGELOG **před** bránou → commit →
`build-release.ps1` pod `pwsh` 7, výstup do souboru → SHA instalátoru →
`--silent-install` přes UAC → EXE/DLL/HKLM kontrola →
`get-live-project-state.ps1 -AsJson` → commit record → 0 dirty.
