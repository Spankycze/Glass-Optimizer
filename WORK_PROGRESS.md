## 17.84.0 - 23. 11. 2026, Dávka 80: kořen balíčku se v logo inventu čte jednou (vydáno jako 17.83.0)

- `PlanLogos` četla `Package.InstalledLocation` dvakrát na balíček (rebase a
  manifest fallback) a `Package.Id` podruhé; WinRT projekce žádnou z těch
  vlastností necacheuje, každý přístup se znovu marshalluje.
- Sonda nad 113 balíčky bez filtru (produkční pasáž jich nechává 81), tvar
  produkčních miss: dvě čtení
  165 ms proti jednomu 97 ms teplý (1,70x), 275 proti 191 ms při studeném
  startu (1,44x), alokace 495 096 -> 338 128 B, verdikty 0 rozdílů ze 113
  cest a 105 nalezených log. Jméno i `FullName` se přebírají z metadata
  průchodu, takže zmizela i cesta, kdy výjimka mimo `try` na
  `package.Id.FullName` mohla uniknout z `Parallel.For`.
- Produkce po instalaci: studená miss pasáž `logoMisses=81 ms=249` proti
  291/298 ms předtím; teplá hits pasáž (132-164 ms) beze změny, tam se
  nic nečte.
- Port logo inventury do Rustu uzavřen měřením: přenositelná část (psaní na
  disk) je 1 ms teplý / 5 ms studený ze 97-165 ms a sken trvalé mapy 0-2 ms,
  zbytek jsou WinRT čtení. `spanky_get_file_metadata` × 113 cest = 1 ms
  teplý / 12 ms studený proti managed `File.Exists` 1 ms => žádné nové ABI.
- Vydáno a nainstalováno jako **17.83.0** (commit `a2559f4`): brána 134,28 s,
  instalátor SHA `A1E29401…0D5B`, EXE `17.83.0.0`, HKLM `17.83.0`, DLL
  `12841E90…CD5E` beze změny. CoreTests 116/116, QualityTests 43/43.

## Dávky 72-79 (17.76.0-17.82.0) – zkráceně

- 79 / 17.82.0 (`64e2116`): publikování RuntimeHostu v bráně vždy spadlo na
  `MSB3030`, protože i s `-p:BuildProjectReferences=false` se odkaz na Core
  vyhodnotí na `BaseOutputPath\Release\<tfm>\…Core.dll`, kterou izolované
  publikování nevytvoří. Brána tam nyní nakopíruje čerstvé Core
  (`RELEASE_HOST_CORE_SEEDED`); `RELEASE_HOST_PUBLISH_MS 3966 -> 846`.

- 78 / 17.81.0 (`642d200`): `spanky_try_set_interface_mtu` pro IPv4 padal vždy
  – `GetIpInterfaceEntry` vrací mrtvé legacy `SitePrefixLength=64` a zápis
  hodnoty nad 32 se odmítá chybou 87. Při AF_INET se posílá nula; sonda
  `devtools/probe-mtu-set-native-fix.ps1` dává `set_rc=1` se stejným MTU před
  i po zápisu. Jádro `12841E90…CD5E` / 667 648 B.
- 77 / 17.80.0: `DebloatSearch.Normalize` memozi složení bez diakritiky
  (limit 4096) – 0,49 ms a 235 543 B na kláves → 0,07-0,09 ms a ~6 B,
  verdikty 2 100/2 100. Není port, přes FFI by se kopírovaly texty.
- 76 / 17.79.0: DF test modernizátoru bez `ping.exe` (6,2 s → 0, 1 026 → 4 ms,
  verdikty 8/8), zápis `store=active` se ověřuje read-backem a v `finally`
  vrací původní hodnotu.
- 75 (bez vydání): zbylí read kandidáti uzavřeni měřením – firewall COM
  0,79 ms/čtení, `winget --version` 121,8 ms proti `Get-AppxPackage`
  128,9 ms, `netsh int tcp show global` 70,0 ms kde text je produkt, LianLi
  `Sleep(120)`; zbylá WMI jsou jen mutace.
- 72-74 / 17.76.0-17.78.0: úklid diagnostiky (45 markerů, mrtvé self-check
  kódy, 147,4 MB uvolněno) a bílé bliknutí při otevírání/zavírání –
  `hbrBackground` třídy `Win32Window` byl `COLOR_WINDOW`, nyní dva štětce
  (tmavý `0x35100C`, světlý `0xF7F8FC`) s idempotencí nad hodnotou třídy.

## Still open

- IPv4 zápis MTU je funkční; důkaz je idempotentní zápis tuté hodnoty, tedy
  skutečná změna MTU na živém rozhraní (a rollback v `finally`) zatím spuštěn
  nebyl.
- Port read strany je měřeně uzavřen a dávka 80 uzavřela i Debloater:
  přenositelná část logo inventury je 1-5 ms, zbytek jsou WinRT čtení
  `Package`, která nelze vyjádřit C-ABI exportem. GTweak zůstává; strážné
  brány, čtecí cesty i ochranná omezení se nemění, žádné živé odinstalace.
- Vizuální potvrzení bliknutí z 17.77.0 dluží uživatel; na dálko se změřit nedá
  (`--smoke` okno je off-screen, `PrintWindow` na WinUI DirectComposition selhává).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal“ 91× a
  dřív měřených 65 selhání `Missing --worker-out` s `Environment.Exit(70)`;
  `CrashDumpService` nemá retenční okno.
- Žádné nové diagnostiky do UI; dávky 76-80 mění jen rozhodovací, čtecí nebo
  sestavovací cestu, žádné UI.
