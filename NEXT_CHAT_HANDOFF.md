# Next chat handoff

## Živý stav (22. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson`)

- Source `17.78.0`, VerifiedRelease `17.77.0`, Installed `17.77.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,93 MB, SHA256
  `4E8CA5F654B23EA6FD50056ACEE5F44CEF95BAD484DFFAA1736C88AD367FB385`,
  install exit 0, HKLM `DisplayVersion=17.77.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`,
  667 648 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer` (tato dávka do něj nesáhla).
  Runtime ABI `0x000D2F00`, `RuntimePolicyAbi` `0x000D1900`, crate 13.9.0.
- Commity: `0a5441a` (dávka 73, bílé bliknutí), `b62562d` + `88547ce`
  (dávka 72), záznam vydání je další.

## Dávka 73 – bílé bliknutí při otevření i zavření (vydáno jako 17.77.0)

- Ohlas uživatele. Dvě příčiny: dva dozvuky úklidu diagnostiky z 17.76.0
  (hlavička `if` bez závorek spolkla `return` – přehled se stavěl dvakrát, a
  `if (key == "overview-hardware-identity-v1")` – cache identity hardware
  nikdy netrefila, výjimku skryl `catch { return false; }`) a systémový
  `COLOR_WINDOW` jako pozadí třídy okna WinUI, který maže plochu ve snímcích bez
  kompozitního XAML (po `Activate` a při zavírací animaci).
- Oprava: oba `return` zpět, `NativeTitleBarService.ApplyClassBackground`
  (`SetClassLongPtrW`, `GCLP_HBRBACKGROUND = -10`, barva chromu `0x35100C` /
  `0xF7F8FC`) volaný v `ConfigureWindow` a `ChangeThemeAsync`. Žádné nové UI.
- Důkazy: `COLOR_WINDOW` změřen `0xFFFFFF`, read-back štětce `4 → 0x10412`,
  log `CLASS_BACKGROUND color=0x35100C`, sken úklidu `scanned_files=35
  dangling=0`, CoreTests 116/116, QualityTests 43/43, brána 132,19 s.
- Nezavřené: vizuální potvrzení bliknutí má posoudit uživatel; sonda ani
  `PrintWindow` to na off-screen smoke okně nedokážou změřit.

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je
  vyčerpaná (dávky 68 zdroj, 69 produkční časy, 71 davkové procesy),
  mutace registrů mají spodní mez danou durabilním zápisem (6,7/6,8/10,8 µs
  proti 1 550 µs za zápis souboru). Smysl má jen další kandidát vybraný
  z produkčních časů, ne další měření stejné třídy; Debloater až úplně
  nakonec.

## poučení pro příště

- A/B sonda musí brát tvary vstupů z výrobní tabulky (počty jmen, počty
  řádků), ne z volitelné sondy; rozdíl N=2 proti N=4 zde otočil verdikt.
- `build-release.ps1` pouze přes `pwsh` 7. Pod `powershell.exe` 5.1 selže na
  `[Convert]::FromHexString` v `Verify-OptimizerReleaseArtifactManifest.ps1`
  a nevznikne žádný instalátor.
- Odstranění jedné logovací věty bez složených závorek pod `if` změní
  sémantiku – `if` si vezme následující příkaz. Kompilátor na něj nemá
  varování a brána ho odhalí jen tehdy, když spadne smoke; vzor musí projít
  mechanicky celý diff včetně větví, které `if` uzavírá `return`.
- Bliknutí před prvním XAML vykreslením řeší pozadí třídy okna, ne obsah `Gridu`:
  `hbrBackground` je process-wide, takže čtení zpět musí porovnávat hodnotu
  třídy, nikoli GDI handle (GDI hodnoty jsou lokální pro proces).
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
