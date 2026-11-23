## 17.85.0 - 23. 11. 2026, Dávka 81: kořen balíčku se čte z AppModel Repository (vydáno jako 17.84.0)

- I po dávce 80 stál každý balíček bez cache maršalování
  `Package.InstalledLocation` (~0,85 ms): 68-85 ms teplý a 114-138 ms studený
  průchod nad 81 pending balíčky.
- Deployment service drží kořen každého balíčku v uživatelském AppModel
  Repository (`…\AppModel\Repository\Packages\<PackageFullName>`, hodnota
  `PackageRootFolder`); klíč sedí přesně na `FullName` pro všech 113 balíčků
  tohoto počítače. Čte se už vydaným bodovým exportem
  `spanky_read_registry_value_utf8` – žádné nové ABI, Runtime ABI zůstává
  `0x000D2F00`.
- Guard: cached kořen se přijme jen pokud obsahuje `AppxManifest.xml`. Dva
  balíčky (Edge Stable a shell link Notepad++) mají v reposáři adresář mimo
  `WindowsApps` – guard je odmítne a autoritou zůstává projekce.
- Sonda na výrobním tvaru (81 pending, 6 čtenářů, tentýž guard): teplý
  68-85 → 1 ms, studený proces 114-138 → 10-24 ms. Parita kořenů 79/81
  shodných a 0 přijatých rozdílů; výsledné cesty k ikoně 81/81 shodné
  (2 přes fallback). Alokace srovnatelné (16-21 kB proti 17-19 kB), k nim se
  žádné tvrzení nedělá.
- Produkce po instalaci: miss pasáž `logoMisses=81 ms=209` proti
  249/291/298 ms; hits pasáž 171 ms (dříve 132-171 ms), tam se kořen čte
  pouze u balíčku, který není v cache.
- Přenos zobrazených jmen zamítnut měřením: reposář drží i `DisplayName` pro
  všech 207 klíčů, ale proti projekci neshodno ani jednou ze 113 (81
  prázdných, 32 ve tvaru `@{…?ms-resource://…}`) – jména zůstávají na
  resource mapě balíčku.
- Vydáno a nainstalováno jako **17.84.0** (commit `fb0bab9`): brána 134,89 s,
  instalátor SHA `2655726A…B6AC`, EXE i RuntimeHost `17.84.0.0`, HKLM
  `17.84.0`, DLL `12841E90…CD5E` beze změny. CoreTests 116/116, QualityTests
  43/43 v bráně.

## Dávky 72-80 (17.76.0-17.83.0) – zkráceně

- 80 / 17.83.0 (`a2559f4`): `PlanLogos` četla `InstalledLocation` dvakrát na
  balíček (rebase + manifest fallback) a `Package.Id` podruhé; WinRT
  projekce vlastnost necacheuje. Nad 113 balíčky 275 → 191 ms studený,
  165 → 97 ms teplý, alokace 495 096 → 338 128 B, 0 rozdílů ze 113 cest.
  `FullName` a jméno se přebírají z metadata průchodu, takže výjimka mimo
  `try` na `package.Id.FullName` už nemůže uniknout z `Parallel.For`.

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
- Read strana je měřeně uzavřená: 68 zdroj, 69 produkční časy, 71 davkové
  procesy, 75 zbylí kandidáti, 76 nástrojová strana, 80 dvojí čtení, 81 kořen
  balíčku. V miss pasáži zbývá ~209 ms, které drží WinRT čtení `DisplayName`
  a `PublisherDisplayName` (~2,3 ms/bal) a psaní na disk – obojí bez
  přenositelného C-ABI tvaru (81 změřeno, disk 1-5 ms).
- GTweak zůstává; strážné brány, čtecí cesty i ochranná omezení se nemění,
  žádné živé odinstalace.
- Vizuální potvrzení bliknutí z 17.77.0 dluží uživatel; na dálko se změřit
  nedá (`--smoke` okno je off-screen, `PrintWindow` na WinUI
  DirectComposition selhává).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal“ 91× a
  dřív měřených 65 selhání `Missing --worker-out` s `Environment.Exit(70)`;
  `CrashDumpService` nemá retenční okno.
- Žádné nové diagnostiky do UI; dávky 76-81 mění jen rozhodovací, čtecí nebo
  sestavovací cestu, žádné UI.
