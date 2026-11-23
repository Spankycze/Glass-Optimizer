## 17.80.0 - 23. 11. 2026, Dávka 76: DF zjištění nativně, MTU zápis s read-back (vydáno jako 17.79.0)

- `WindowsModernizerService.OptimizeNetworkAsync` už pro DF test nespouští
  `ping.exe` – volá vydaný `spanky_try_ipv4_df_echo` a nástroj zůstal jen jako
  fallback, když jádro nedá verdikt. Tím padl i rozsudek podle textu `TTL=`,
  který je citlivý na jazyk systému.
- Změřeno idempotentním během, kdy se nezapisovala žádná vyšší hodnota: verdikty
  8/8 shodné (1.1.1.1 payloady 1 444/1 460/1 464/1 472 + TEST-NET bez odpovědi),
  nástroj 1 026 ms na zjištění, jádro 4 ms při úspěchu a 1 ms při DF zamítnutí,
  bez odpovědi 2 000 ms proti 2 900 ms. Šest spouštění procesu (6,2 s) je
  nulových. Pomůcka: `devtools/probe-mtu-df-native.ps1`.
- Zápis `netsh … store=active` se nově čte zpět přes
  `spanky_try_get_interface_mtus` s prodlevami 80/180/350 ms; nesedí-li
  read-back, kandidát se přeskočí a nic se nepotvrdí persistentně. Dosud se
  výsledek zápisu ignoroval.
- Uzavřeno měřením: `spanky_try_set_interface_mtu` pro AF_INET padá i zvýšeně se
  všemi třemi identifikátory na chybu 87, protože `GetIpInterfaceEntry` vrací
  IPv4 `SitePrefixLength=64` a `SetIpInterfaceEntry` hodnotu nad 32 odmítá;
  pro AF_INET6 tentýž export projde. Oprava by zapsala legacy pole na 0, což
  už není idempotentní zápis – čeká na pokyn, Modernizátor zůstává u netsh.
- Vydáno a nainstalováno jako **17.79.0** (commit `fe989dd`): instalátor SHA
  `B1A22DC4…99DD`, 46,93 MB, EXE `17.79.0.0`, HKLM `17.79.0`,
  DLL `7473440E…21C5` beze změny (dávka měnila jen C#). CoreTests 116/116,
  QualityTests 43/43. Přesné `total=` brány se ztratilo spolu se stdout prvního
  pokusu (redirekt do souboru selhal); checkpoint `outcome=OK`,
  `builtVersion=17.79.0` z 06:51:13.

## Dávka 75 (bez vydání) – zkráceně

- Kandidáty jen z produkčních časů, všechny změřeny: firewall late-bound COM
  0,79 ms/čtení při cache 20 s, `winget --version` 121,8 ms proti
  `Get-AppxPackage` 128,9 ms s lišícím se stringem, `netsh int tcp show global`
  70,0 ms kde text je produkt, `LianLiSlInfinityService` řídí `Thread.Sleep(120)`
  na kanál. Memory je nativní, zbylé WMI jsou jen metody (mutace).
- powercfg, schtasks, `wevtutil el`, `flushdns`, snapshot adaptérů i registry
  point-reads už jsou native-first; `SLOW powercfg.exe` v `process.log` je
  nástrojová strana A/B harnessu.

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
- Očíslený, ale nerealizovaný úkol: memoizace foldu nad diakritikou ve filtru
  Debloateru (0,537 ms a 238 623 B na kláves) – managed oprava, ne port.
- Vizuální potvrzení bliknutí z 17.77.0 dluží uživatel; na dálko se změřit nedá
  (`--smoke` okno je off-screen, `PrintWindow` na WinUI DirectComposition selhává).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal“ 91× a
  dřív měřených 65 selhání `Missing --worker-out` s `Environment.Exit(70)`;
  `CrashDumpService` nemá retenční okno.
- Žádné nové diagnostiky do UI; dávka 76 mění jen čtecí a rozhodovací cestu
  Modernizátoru, žádné UI.
