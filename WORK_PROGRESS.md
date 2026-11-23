## 17.81.0 - 23. 11. 2026, Dávka 77: složení bez diakritiky se ve filtru memoizuje (vydáno jako 17.80.0)

- Filtr seznamu Debloateru i dialog výběru překládaly každý řádek bez diakritiky
  znovu: při každém klávesi se složila tři pole všech stovek řádků.
  `DebloatSearch.Normalize` nyní drží složené texty v memozi (čistá funkce textu,
  limit 4096 s vyprázdněním) – žádná invalidace není potřeba, položka platí,
  dokud platí její text.
- Sonda na výrobním tvaru (300 řádků × 3 pole × 7 dotazů): verdikty 2 100/2 100
  bez rozdílu. Původní cesta 0,49 ms a 235 543 B na kláves, s memozí
  0,07-0,09 ms a ~6 B, tedy 5,2-6,7× rychleji a 41 220× méně alokací. Není to
  port do Rustu – přes FFI by se jen přidalo kopírování textů; API (`Normalize`,
  `Contains`) ani chování filtru se nezměnily.
- Vydáno a nainstalováno jako **17.80.0** (commit `0ae0184`): brána 124,84 s,
  instalátor SHA `24A60459…4BCE`, 46,93 MB, EXE `17.80.0.0`, HKLM `17.80.0`,
  DLL `7473440E…21C5` beze změny. CoreTests 116/116, QualityTests 43/43.
- Pomůcka: brána maže `artifacts/`, takže `| tee artifacts/…log` ztratí celý log
  – logovat mimo `artifacts` a verdikt brát z `LAST_RELEASE_CHECKPOINT.json`.

## Dávka 76 (17.79.0) – zkráceně

- Modernizátor DF testu: šest spouštění `ping.exe` (6,2 s) → nula, 1 026 ms →
  4 ms na zjištění, verdikty 8/8, rozsudek bez textu `TTL=` (citlivý na jazyk
  OS); zápis `netsh … store=active` se ověřuje read-backem
  `spanky_try_get_interface_mtus` (80/180/350 ms) a bez potvrzení se v `finally`
  vrátí původní hodnota. Brána 06:51:13, SHA `B1A22DC4…99DD`, EXE `17.79.0.0`.
- Uzavřeno měřením: `spanky_try_set_interface_mtu` pro AF_INET padá i zvýšeně se
  všemi třemi identifikátory na chybu 87, protože `GetIpInterfaceEntry` vrací
  IPv4 `SitePrefixLength=64` a `SetIpInterfaceEntry` hodnotu nad 32 odmítá; pro
  AF_INET6 tentýž export projde. Oprava by zapsala legacy pole na 0, což už není
  idempotentní zápis – čeká na pokyn, Modernizátor zůstává u netsh.
- `MIB_IPINTERFACE_ROW` má jen `NlMtu` (1492 ≡ sloupec v `netsh show
  subinterfaces`), kdežto .NET `IPv4InterfaceProperties.Mtu` vrací link MTU
  (1488) – idempotentní cíl musí být čten týmž API.

## Dávka 75 (bez vydání) – zkráceně

- Kandidáty jen z produkčních časů, všechny změřeny: firewall late-bound COM
  0,79 ms/čtení při cache 20 s, `winget --version` 121,8 ms proti
  `Get-AppxPackage Microsoft.DesktopAppInstaller` 128,9 ms s lišícím se stringem,
  `netsh int tcp show global` 70,0 ms kde text je produkt,
  `LianLiSlInfinityService` řídí `Thread.Sleep(120)` na kanál. Memory je
  nativní, zbylé WMI jsou jen metody (mutace); powercfg, schtasks, `wevtutil el`,
  `flushdns`, snapshot adaptérů i registry point-reads už jsou native-first.

## Dávky 72-74 (17.76.0-17.78.0) – zkráceně

- 72: úklid diagnostiky – mrtvé self-check kódy (41 členů `CursorDiagnostics`,
  `SelfDiagnosticsService`, celý `CrashReportService`), 45 markerů
  `_PHASE/_STAGE/_BATCH` pryč (26,7 % řádků a 28,5 % bajtů starého session logu),
  46 stažených API signatur v `quality-reviewed-api-retirements.txt`, uvolněno
  147,4 MB. Brána 153,3 s, SHA `B992AE21…E170`.
- 73: bílé bliknutí při otevírání i zavírání mělo dvě příčiny – dva dozvuky
  úklidu z 72 (hlavička `if` bez závorek spolkla `return`, takže přehled se stavěl
  dvakrát a cache identity hardware nikdy netrefila) a `hbrBackground` třídy
  `Microsoft.UI.Window.Win32Window` = `COLOR_WINDOW` (`0xFFFFFF`) u snímků bez
  kompozitního XAML. `NativeTitleBarService.ApplyClassBackground`
  (`SetClassLongPtrW`, `GCLP_HBRBACKGROUND = -10`) nastavuje barvu chromu,
  read-back `4 → 0x10412`. Brána 132,19 s, SHA `4E8CA5F6…FB385`.
- 74: štětec držel jen naposledy použitý handle, přepnutí motivu ho tvořilo
  znovu. Nyní dva (tmavý `0x35100C`, světlý `0xF7F8FC`), idempotence se zjišťuje
  z hodnoty třídy (je sdílená pro všechna okna, GDI handle jsou procesové);
  při zamítnutí se štětec uvolní `DeleteObject`. Vydáno jako 17.78.0, brána
  139,94 s, SHA `A1E7372E…16A7`.

## Still open

- Rozhodnutí pro uživatele: oprava `spanky_try_set_interface_mtu` pro IPv4 vyžaduje
  jeden ne-idempotentní zápis legacy pole `SitePrefixLength=0` na živé rozhraní.
- Port read strany je měřeně uzavřen; mimo Debloater/GTweak, který jde pořadím
  úplně nakonec, nezůstává kandidát na přenos do Rustu. Debloater opatrně:
  strážné brány, čtecí cesty a ochranná omezení zůstanou, žádné živé odinstalace.
- Memoizace foldu ve filtru Debloateru je hotová (17.80.0); mimo ni zbývá u
  Debloateru už jen jeho vlastní funkce, která jde pořadím úplně nakonec.
- Vizuální potvrzení bliknutí z 17.77.0 dluží uživatel; na dálko se změřit nedá
  (`--smoke` okno je off-screen, `PrintWindow` na WinUI DirectComposition selhává).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal“ 91× a
  dřív měřených 65 selhání `Missing --worker-out` s `Environment.Exit(70)`;
  `CrashDumpService` nemá retenční okno.
- Žádné nové diagnostiky do UI; dávky 76 i 77 mění jen rozhodovací/čtecí cestu,
  žádné UI.
