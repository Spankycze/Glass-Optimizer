## 17.82.0 - 23. 11. 2026, Dávka 78: IPv4 MTU se nativně zapíše (vydáno jako 17.81.0)

- `spanky_try_set_interface_mtu` pro IPv4 dosud padal pokaždé:
  `GetIpInterfaceEntry` vrací mrtvé legacy pole `SitePrefixLength` jako 64 a
  `SetIpInterfaceEntry` hodnotu nad 32 odmítá chybou 87, takže přečtený řádek
  šel zapsat zpět jen u IPv6. Při zápisu pro AF_INET se nyní posílá nula –
  dokumentovaná hodnota pro toto nepodporované pole.
- Důkaz zvýšenou idempotentní sondou `devtools/probe-mtu-set-native-fix.ps1`
  (zapisuje MTU, který rozhraní už má): Ethernet index 9, IPv4 `set_rc=1`,
  1492 před i po zápisu, read-back týmž API sedí; IPv6 `set_rc=1`, 1488.
  Před opravou `set_rc=0` s chybou 87. Jediný trvalý vedlejší efekt je
  `SitePrefixLength` 64 -> 0, aktivní MTU se nezměnilo.
- Změna uvnitř existujícího exportu: podpis ani ABI (`0x000D2F00`) se nemění,
  přeložené jádro ano – `Spanky.NativeCore.dll` 667 648 B, SHA256
  `12841E90…CD5E` (dříve `7473440E…21C5`), commit `642d200`.
  `cargo fast-check` i `cargo clippy --all-targets` čisté.
- Vydáno a nainstalováno jako **17.81.0**: brána 141,21 s, instalátor SHA
  `F2201519…FE039`, 46,93 MB, EXE `17.81.0.0`, HKLM `17.81.0`, DLL v
  Program Files shodná se zdrojovou. CoreTests 116/116 (v bráně 24),
  QualityTests 43/43.
- Pomůcka: `MSB3030` při publish RuntimeHostu ošetřuje `RELEASE_HOST_SAFE_RETRY`
  a brána běží dál; gate log vždy mimo `artifacts/`, verdikt z
  `LAST_RELEASE_CHECKPOINT.json`.

## Dávka 77 (17.80.0) – zkráceně

- `DebloatSearch.Normalize` drží memozi složení bez diakritiky (limit 4096 s
  vyprázdněním): filtr i dialog výběru skládaly při každém klávesi tři pole
  všech stovek řádků znovu. Sonda na výrobním tvaru (300 řádků × 3 pole × 7
  dotazů): verdikty 2 100/2 100, 0,49 ms a 235 543 B na kláves → 0,07-0,09 ms
  a ~6 B (5,2-6,7×, 41 220× méně alokací). Není to port – přes FFI by se jen
  kopírovaly texty; API ani chování filtru se nezměnily. Brána 124,84 s,
  SHA `24A60459…4BCE`, DLL beze změny.

## Dávka 76 (17.79.0) – zkráceně

- Modernizátor DF testu: šest spouštění `ping.exe` (6,2 s) → nula, 1 026 ms →
  4 ms, verdikty 8/8 bez textu `TTL=`; zápis `netsh … store=active` se ověřuje
  read-backem `spanky_try_get_interface_mtus` a bez potvrzení se v `finally`
  vrátí původní hodnota. Brána 06:51:13, SHA `B1A22DC4…99DD`, EXE `17.79.0.0`.
- Uzavřeno měřením: `spanky_try_set_interface_mtu` pro AF_INET padal i zvýšeně se
  všemi třemi identifikátory na chybu 87, protože `GetIpInterfaceEntry` vrací
  IPv4 `SitePrefixLength=64` a `SetIpInterfaceEntry` hodnotu nad 32 odmítá; pro
  AF_INET6 tentýž export prošel. Oprava (zápis legacy pole na 0) je dávka 78,
  Modernizátor zůstává u netsh.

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

- IPv4 zápis MTU je funkční; důkaz je idempotentní zápis tuté hodnoty, tedy
  skutečná změna MTU na živém rozhraní (a rollback v `finally`) zatím spuštěn
  nebyl.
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
- Žádné nové diagnostiky do UI; dávky 76, 77 i 78 mění jen rozhodovací/čtecí
  cestu, žádné UI.
