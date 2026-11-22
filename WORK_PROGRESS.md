## 17.78.0 - 22. 11. 2026, Dávka 73: bílé bliknutí při otevření i zavření (vydáno jako 17.77.0)

- Uživatel ohlásil bílé probliknutí UI při otevírání i zavírání. Dvě příčiny,
  obě vznikly u nás. (1) Dozvuky úklidu diagnostiky z 17.76.0: odmazaný log
  býval jediným tělem `if` bez složených závorek, takže hlavička spolkla příkaz
  za sebou. V `MainWindow.SectionCore.cs` se `return` za postavou přehledu
  vykonával jen při `LogService.PerformanceDiagnosticsEnabled` (v produkci
  `false`) → přehled propadl do obecného sestavení sekce a strana se postavila
  dvakrát. V `PersistentHardwareCacheService.TryReadMachineStable` totéž platilo
  jen pro klíč `overview-hardware-identity-v1`; ostatní klíče spadly do větve pro
  `string`, `GetString()` na objektovém payloadu hodil výjimku a
  `catch { return false; }` ji skryl → cache identity hardware nikdy netrefila a
  profil se znovu zjišťoval. (2) Třída okna `Microsoft.UI.Window.Win32Window` má
  nenulový `hbrBackground`, proto GDI maže klientskou plochu systémovým
  `COLOR_WINDOW` (na tomto stroji změřeno `0xFFFFFF`) v každém snímku bez
  kompozitního XAML – tedy hned po `Activate` i během animačního zavírání.
- Oprava bez nových UI prvků: `NativeTitleBarService.ApplyClassBackground`
  nastaví třídě vlastní štětec (`SetClassLongPtrW`, `GCLP_HBRBACKGROUND = -10`)
  v barvě chromu, kterou aplikace už používá (`0x35100C` / `0xF7F8FC`); voláno z
  `ConfigureWindow` a `ChangeThemeAsync`. Read-back potvrdil hodnotu třídy
  `4 → 0x10412` a log `CLASS_BACKGROUND color=0x35100C`. Předchozí štětec
  záměrně neuvolňujeme – třídní štětec žije pro celý proces.
- Sken 35 souborů úklidu na vzor „odstraněný řádek = jediné tělo if“: `dangling=0`.
- Vydáno a nainstalováno jako **17.77.0** (commit `0a5441a`): brána 132,19 s,
  exit 0; instalátor SHA
  `4E8CA5F654B23EA6FD50056ACEE5F44CEF95BAD484DFFAA1736C88AD367FB385`, 46,93 MB;
  install exit 0; EXE `17.77.0.0`, HKLM `17.77.0`, live `SourceVersion=17.78.0`.
  Nativní DLL beze změny:
  `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`, 667 648 B,
  ABI `0x000D2F00`.
- Cílené ověření: CoreTests 116/116, QualityTests 43/43, build Core i appky bez
  chyb. Vizuální potvrzení bliknutí dlužíme – posoudí uživatel při příštím
  otevření a zavření.

## Dávka 72 (17.76.0) – zkráceně

- Úklid diagnostiky ve čtyřech rozsazích: mrtvé self-check kódy
  (`CursorDiagnostics` se 41 členy, `CursorThemeService.GetDiagnostics`,
  `SelfDiagnosticsService.RunAsync`, celý `CrashReportService`, mrtvý HUD
  wrapper), 45 markerů `_PHASE/_STAGE/_BATCH` pryč (26,7 % řádků a 28,5 % bajtů
  starého session logu), `BeginScope` netiskne `START` a `END` jen nad 200 ms,
  46 stažených API signatur připsáno do `quality-reviewed-api-retirements.txt`,
  uvolněno 147,4 MB na disku.
- Brána tehdy zachytila tři odmazané logy jako jediné tělo `if` → fix `88547ce`;
  další dva prošly až do vydané 17.76.0 a napravuje je Dávka 73.
- Brána 153,3 s, instalátor SHA
  `B992AE218FDE579905BD30FA60D120B43C11B65D7CD1BE3E61EF13E85A01E170`, install
  exit 0, EXE i DLL `17.76.0.0`, HKLM `17.76.0`.

## Dávka 71 (17.75.0) – zkráceně

- Davkový snapshot jmen procesů se do `StopProcessesAsync` nevrátil: výrobní
  dvojice jmen dávají 0,80–0,86× (sonda se čtyřmi jmény tvrdila 2,15×),
  prázdný výsledek vrací `-1`, což je zároveň sentinel „žádný verdikt“.
  Návrat z blobu `8df1a5e~1`, 46,41 s build. Brána 143,84 s, SHA
  `9523D5298425E70F4BA3DC63323FE99EB8A614C3D355100D905DC81DF07936D9`.

## Still open

- Read strana portu je vyčerpaná (dávky 68, 69, 71); mimo GTweak/Debloater,
  který jde až úplně nakonec, nezůstává další kandidát na port.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal“
  91× v logu a dříve měřených 65 selhání `Missing --worker-out` s
  `Environment.Exit(70)`; `CrashDumpService` nemá retenční okno.
- Jakékoli nové diagnostiky do UI jsou zakázané; tato dávka přidala jen
  nativní nastavení štětce, žádné panel ani metriky.
