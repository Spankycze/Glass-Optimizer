## 17.79.0 - 23. 11. 2026, Dávka 75: změřené uzávěrky portu – žádný zbývající kandidát do Rustu nepřejde

- Kandidáty jsem bral výhradně z produkčních časů a logů a každou cestu změřil.
  Žádná z nich do NativeCore nepjde, takže dávka neobsahuje změnu kódu ani vydání.
- `FirewallStateService.ReadFresh` (pozdně vázané `dynamic` COM přes
  `HNetCfg.FwPolicy2`): 60 volání 47,4 ms = 0,79 ms na čtení, nad tím cache 20 s a
  persistenční cache. Early-bound rozhraní by ušetřilo zlomek ms za nové ABI –
  zamítnuto.
- `winget --version` 121,8 ms proti `Get-AppxPackage Microsoft.DesktopAppInstaller`
  128,9 ms, a výstupy se liší (`v1.29.380` proti `1.29.380.0`) – bez výhry i bez
  parity, zamítnuto.
- `netsh int tcp show global` 70,0 ms; výstupní text je produkt (ukládá se a
  zobrazuje doslovně, štítky jsou anglické i na CZ OS) – port by změnil význam,
  zamítnuto.
- `LianLiSlInfinityService`: režii drží `Thread.Sleep(120)` na kanál, FFI přechody
  nejsou rozpočet – zamítnuto.
- Memory už je nativní (`TryReadMemoryState`, `TryReadPagefileUsage`,
  `TryGetMemoryCompressionState`); zbylé WMI je jen metoda Enable/Disable, tedy
  mutace, kterou nelze ověřit bez živé změny systému – zůstává managed.
- Prošel jsem cestu po cestě i powercfg, schtasks, `wevtutil el`,
  `ipconfig /flushdns`, snapshot adaptérů a registry point-reads: všechno je už
  native-first s nástrojovým fallbackem. Šest záznamů `SLOW powercfg.exe`
  (průměr 4,1 s) je záměrná nástrojová strana A/B harnessu, ne produkční cesta.
- Nově očíslovaný úkol (nesahám na něj, Debloater je pořadím poslední): filtr
  seznamu Debloateru přepočítává fold nad diakritikou pro každý řádek při každém
  klávesi. Změřeno ve zkompilovaném C# na 300 řádcích × 3 pole × 7 dotazů:
  0,537 ms a 238 623 B alokace na jeden kláves. Oprava je managed memoizace
  složených řádků, nikoli Rust.
- Pomůcka: `devtools/probe-marker-timings.ps1` agreguje `*Ms=` markery z
  produkčních logů jako N × p90. Pole `ageMs` je stáří cache, ne čas práce, a musí
  se z agregace vyloučit – jinak stráví 46 minut „stáří“ jako 2,7 s práci.
- Bez vydání: Source `17.79.0`, Installed `17.78.0.0` (live gate 23. 11. 00:04),
  ABI `0x000D2F00`, DLL `7473440E…21C5` / 667 648 B, strom bez cizích změn.

## Dávka 74 (17.78.0) – zkráceně

- `ApplyClassBackground` držel jen naposledy použitý handle, takže přepnutí motivu
  štětec vytvořilo znovu. Nyní jsou dva (tmavý `0x35100C`, světlý `0xF7F8FC`) a
  idempotence se zjišťuje z hodnoty třídy, která je sdílená pro všechna okna;
  při zamítnutí se štětec uvolní (`DeleteObject`), při úspěchu zůstává referencovaný.
- Vydáno a nainstalováno jako **17.78.0** (commit `8c3d8a6`): brána 139,94 s,
  instalátor SHA `A1E7372E92FD4B5B125052393676E478B61FF153B7EEAAE4AFD7361FAEE316A7`,
  46,93 MB, install exit 0, EXE `17.78.0.0`, HKLM `17.78.0`. CoreTests 116/116,
  QualityTests 43/43.

## Dávka 73 (17.77.0) – zkráceně

- Uživatel ohlásil bílé probliknutí při otevírání i zavírání. Dvě příčiny:
  (1) dva dozvuky úklidu diagnostiky z 17.76.0, kde hlavička `if` bez závorek
  spolkla `return` – přehled se stavěl dvakrát a `TryReadMachineStable` platil jen
  pro `overview-hardware-identity-v1`, takže cache identity hardware nikdy
  netrefila; (2) třída okna `Microsoft.UI.Window.Win32Window` má `hbrBackground` =
  `COLOR_WINDOW` (změřeno `0xFFFFFF`), takže GDI maže plochu ve snímcích bez
  kompozitního XAML.
- `NativeTitleBarService.ApplyClassBackground` (`SetClassLongPtrW`,
  `GCLP_HBRBACKGROUND = -10`) nastaví třídě barvu chromu; read-back
  `4 → 0x10412`. Brána 132,19 s, SHA `4E8CA5F6…FB385`, commit `0a5441a`.

## Dávka 72 (17.76.0) – zkráceně

- Úklid diagnostiky: mrtvé self-check kódy (41 členů `CursorDiagnostics`,
  `SelfDiagnosticsService.RunAsync`, celý `CrashReportService`), 45 markerů
  `_PHASE/_STAGE/_BATCH` pryč (26,7 % řádků a 28,5 % bajtů starého session logu),
  `BeginScope` netiskne `START`, 46 stažených API signatur připsáno do
  `quality-reviewed-api-retirements.txt`, uvolněno 147,4 MB.
- Brána 153,3 s, SHA `B992AE21…E170`, EXE i DLL `17.76.0.0`, HKLM `17.76.0`.

## Still open

- Port read i mutační strany je měřeně uzavřen; mimo Debloater/GTweak, který jde
  pořadím úplně nakonec, nezůstává kandidát na přenos do Rustu.
- Očíslený, ale nerealizovaný úkol: memoizace foldu nad diakritikou ve filtru
  Debloateru (0,537 ms a 238 623 B na kláves) – managed oprava, ne port.
- Vizuální potvrzení bliknutí z 17.77.0 dluží uživatel; na dálko se změřit nedá
  (`--smoke` okno je off-screen, `PrintWindow` na WinUI DirectComposition selhává).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal“ 91× a
  dřív měřených 65 selhání `Missing --worker-out` s `Environment.Exit(70)`;
  `CrashDumpService` nemá retenční okno.
- Žádné nové diagnostiky do UI; dávka 75 nezměnila ani řádek kódu aplikace.
