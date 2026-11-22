# Next chat handoff

## Živý stav (22. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson`)

- Source `17.79.0`, VerifiedRelease `17.78.0`, Installed `17.78.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,93 MB, SHA256
  `A1E7372E92FD4B5B125052393676E478B61FF153B7EEAAE4AFD7361FAEE316A7`,
  install exit 0, HKLM `DisplayVersion=17.78.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`,
  667 648 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer` (dávky 73 i 74 do něj nesáhly).
  Runtime ABI `0x000D2F00`, `RuntimePolicyAbi` `0x000D1900`, crate 13.9.0.
- Commity: `8c3d8a6` (dávka 74, jeden štětec na motiv), `0a5441a` (dávka 73,
  bílé bliknutí), `e20822f` (záznam vydání 17.77.0).

## Dávka 73 + 74 – bílé bliknutí při otevření i zavření (17.77.0, 17.78.0)

- Ohlas uživatele. Dvě příčiny: dva dozvuky úklidu diagnostiky z 17.76.0
  (hlavička `if` bez závorek spolkla `return` – přehled se stavěl dvakrát, a
  podmíněný `return` jen pro klíč `overview-hardware-identity-v1` – cache
  identity hardware nikdy netrefila, výjimku skryl `catch { return false; }`)
  a systémový `COLOR_WINDOW` jako pozadí třídy okna WinUI, které maže plochu ve
  snímcích bez kompozitního XAML (po `Activate` i při zavírací animaci).
- Oprava: oba `return` zpět a `NativeTitleBarService.ApplyClassBackground`
  (`SetClassLongPtrW`, `GCLP_HBRBACKGROUND = -10`) s barvami chromu
  `0x35100C` / `0xF7F8FC`, volané z `ConfigureWindow` a `ChangeThemeAsync`.
  Dávka 74 z toho udělala dva trvale kešované štětce; idempotence se testuje
  hodnotou třídy, ne naposledy použitím handlem.
- Důkazy: `COLOR_WINDOW` změřen `0xFFFFFF`, read-back třídy `4 → 0x10412`, log
  `CLASS_BACKGROUND color=0x35100C`, sken úklidu 35 souborů `dangling=0`,
  CoreTests 116/116, QualityTests 43/43, brány 132,19 s a 139,94 s.
- Nezavřené: vizuální potvrzení bliknutí má posoudit uživatel; na dálko ho
  nelze změřit (`--smoke` okno je off-screen, `PrintWindow` na WinUI
  DirectComposition selhává).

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
- Bliknutí před prvním XAML vykreslením řeší pozadí třídy okna, ne obsah
  `Gridu`: hodnota `hbrBackground` patří třídě a je sdílená pro všechna okna
  téže třídy, takže idempotence i čtení zpět se dělají nad hodnotou třídy –
  GDI handle jsou lokální pro proces a nedají se porovnávat mezi procesy.
- Počet stejných řádků v `window.log` nedokazuje, že se volání opakovalo v
  jednom procesu: `LogService` zapisuje do sdíleného souboru bez PID a brána
  i instalátor pouštějí aplikaci víckrát. Dávka 74 to takhle mylně připisela
  přepínání motivů.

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
