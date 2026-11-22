## 17.79.0 - 22. 11. 2026, Dávka 74: štětec pozadí se při přepnutí motivu nesmí tvořit znovu (vydáno jako 17.78.0)

- Zpřesnění nedávné opravy bliknutí: `ApplyClassBackground` držel jen
  naposledy použitý handle, takže přepnutí motivu vytvořilo nový štětec a
  návrat na předchozí další. Nyní jsou štětce dva (tmavý `0x35100C`, světlý
  `0xF7F8FC`) a idempotence se zjišťuje z hodnoty třídy, která je sdílená pro
  všechna okna téže třídy – opakované volání pak nevytvoří nic. Při zamítnutí
  se štětec uvolní (`DeleteObject`), při úspěchu zůstává referencován třídou.
- Korekce důkazu: 20 položek `CLASS_BACKGROUND` v `window.log` způsobily po
  sobě jdoucí smoke běhy brány, ne přepínání motivů – ty probíhaly vždy v
  tmavém motivu a každý běh byl vlastní proces.
- Vydáno a nainstalováno jako **17.78.0** (commit `8c3d8a6`): brána 139,94 s,
  exit 0; instalátor SHA
  `A1E7372E92FD4B5B125052393676E478B61FF153B7EEAAE4AFD7361FAEE316A7`, 46,93 MB;
  install exit 0; EXE `17.78.0.0`, HKLM `17.78.0`, live `SourceVersion=17.79.0`.
  Nativní DLL beze změny:
  `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`, 667 648 B,
  ABI `0x000D2F00`.
- CoreTests 116/116, QualityTests 43/43; textová korekce CHANGELOGu bez
  dalšího vydání.

## Dávka 73 (17.77.0) – zkráceně

- Uživatel ohlásil bílé probliknutí při otevírání i zavírání. Dvě příčiny:
  (1) dva dozvuky úklidu diagnostiky z 17.76.0, kde hlavička `if` bez závorek
  spolkla `return` – přehled se stavěl dvakrát (`MainWindow.SectionCore.cs`) a
  `PersistentHardwareCacheService.TryReadMachineStable` platil jen pro
  `overview-hardware-identity-v1`, ostatní klíče shodily výjimku skrytou v
  `catch { return false; }` → cache identity hardware nikdy netrefila;
  (2) třída okna `Microsoft.UI.Window.Win32Window` má nenulový `hbrBackground`,
  takže GDI maže plochu systémovým `COLOR_WINDOW` (změřeno `0xFFFFFF`) ve
  snímcích bez kompozitního XAML – po `Activate` i při zavírací animaci.
- `NativeTitleBarService.ApplyClassBackground` (`SetClassLongPtrW`,
  `GCLP_HBRBACKGROUND = -10`) nastaví třídě barvu chromu; read-back
  `4 → 0x10412`, log `CLASS_BACKGROUND color=0x35100C`; voláno z
  `ConfigureWindow` a `ChangeThemeAsync`. Sken úklidu: `dangling=0`.
- Brána 132,19 s, instalátor SHA
  `4E8CA5F654B23EA6FD50056ACEE5F44CEF95BAD484DFFAA1736C88AD367FB385`, EXE
  `17.77.0.0`, HKLM `17.77.0`, commit `0a5441a`. Vizuální potvrzení bliknutí
  dlužíme – posoudí uživatel.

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

- Read strana portu je vyčerpaná (dávky 68 zdroj, 69 produkční časy, 71
  davkové procesy); mimo GTweak/Debloater, který jde až úplně nakonec,
  nezůstává další kandidát na port.
- Vizuální potvrzení bliknutí z 17.77.0 zatím nedal uživatel; na dálko ho
  nelze změřit (`--smoke` okno je off-screen, `PrintWindow` na WinUI
  DirectComposition selhává).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal“
  91× v logu a dříve měřených 65 selhání `Missing --worker-out` s
  `Environment.Exit(70)`; `CrashDumpService` nemá retenční okno.
- Jakékoli nové diagnostiky do UI jsou zakázané; dávky 73 a 74 změnily jen
  nativní pozadí třídy okna, žádný panel ani metriky.
