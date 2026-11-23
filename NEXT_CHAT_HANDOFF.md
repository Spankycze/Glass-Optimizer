# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` v 06:54)

- Source `17.80.0`, VerifiedRelease `17.79.0`, Installed `17.79.0.0`,
  `SourceHasUnreleasedChanges=true` (jen bumpy stavové soubory po bráně).
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,93 MB, SHA256
  `B1A22DC4921121529D383DD70C8C749C935724A88CA0266CF05CD060841899DD`,
  HKLM `DisplayVersion=17.79.0`, EXE `17.79.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`,
  667 648 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer` (dávka 76 měnila jen C#).
  Runtime ABI `0x000D2F00`, `RuntimePolicyAbi` `0x000D1900`, crate 13.9.0.
- Commity: `fe989dd` (dávka 76), `9435015` (dávka 75), `51c5dff`+`8c3d8a6`
  (dávka 74), `0a5441a` (dávka 73).

## Dávka 76 (vydáno jako 17.79.0) – DF zjištění nativně, MTU read-back

- Modernizátor `OptimizeNetworkAsync`: šest `ping.exe` (celkem 6,2 s) nahrazen
  vydaným `spanky_try_ipv4_df_echo`; 1 026 ms → 4 ms na zjištění, verdikty 8/8,
  rozsudek přestal záviset na textu `TTL=`. Fallback na nástroj jen když jádro
  nedá verdikt.
- Zápis `store=active` se ověřuje read-backem
  `spanky_try_get_interface_mtus` (80/180/350 ms) a v `finally` se vrátí
  původní hodnota; persistentní potvrzení se bez read-backu neděje.
- Uzávěrka: `spanky_try_set_interface_mtu` pro AF_INET padá na chybu 87,
  protože round-trip row nese IPv4 `SitePrefixLength=64` (nad 32). Pro AF_INET6
  tentýž export projde. `MtuOptimizerService.ApplyAsync` na tom končí i v
  17.79.0 – oprava čeká na rozhodnutí uživatele, nebyl to idempotentní zápis.

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je měřeně
  uzavřená (68 zdroj, 69 produkční časy, 71 davkové procesy, 75 zbylí
  kandidáti); 76 otevřela a hned uzavřela nástrojovou stranu DF/MTU. Smysl má
  jen Debloater/GTweak, který uživatel nechal úplně na konec, a uvnitř něj
  memoizace foldu nad diakritikou (managed, 0,537 ms a 238 623 B na kláves).
- Debloater opatrně: strážné brány, čtecí cesty a ochranná omezení zůstanou,
  žádné živé odinstalace ani plošné vypínání služeb.
- Volitelné, potřebuji pokyn: zápis `SitePrefixLength=0` v
  `spanky_try_set_interface_mtu` (jedna ne-idempotentní legacy hodnota na živém
  IPv4 rozhraní), jinak zůstává `MtuOptimizerService` na IPv4 větví nefunkční.

## poučení pro příště

- Mikrobenchmark v PowerShellu nadhadnotí smyčku o dva řády (fold tam vyšel
  92 µs, ve zkompilovaném C# 0,54 ms na průchod 900 řádků × 3 poli). Rozhodovat
  musí zkompilovaná sonda.
- Agregátor markerů musí vyloučit `ageMs`: je to stáří cache, ne čas práce. Bez
  toho vyjde `BCD_UI_PERSISTENT_HIT` jako 2,7 s práce, ač je to 46 minut stáří.
- A/B sonda musí brát tvary vstupů z výrobní tabulky (počty jmen, počty řádků),
  ne z volitelné sondy; rozdíl N=2 proti N=4 už zde otočil verdikt.
- `build-release.ps1` pouze přes `pwsh` 7. Pod `powershell.exe` 5.1 selže na
  `[Convert]::FromHexString` a nevznikne žádný instalátor.
- Odstranění jedné logovací věty bez složených závorek pod `if` změní sémantiku –
  `if` si vezme následující příkaz; kompilátor nevaruje a brána to chytila jen
  přes smoke.
- Pozadí třídy okna (ne obsah `Gridu`) rozhoduje bliknutí před prvním XAML
  vykreslením a `hbrBackground` je sdílená pro všechna okna – idempotence se
  testuje nad hodnotou třídy, ne nad handlem (GDI handle jsou procesové).
  Počet stejných řádků v logu přesto není důkaz opakování v jednom procesu:
  `LogService` zapisuje bez PID a brána i instalátor pouštějí aplikaci víckrát.
- `pwsh -File build-release.ps1 > soubor` přes Git Bash soubor nevytvořil a
  stdout brány se ztratil; verdikt má zdroj v
  `.ai-state/LAST_RELEASE_CHECKPOINT.json` (`outcome=OK`, `builtVersion`) a
  `RELEASE_OK` je tištěno až po všech gatech. Nikdy nehlásit `total=` sekundy,
  které jsem neviděl.
- `MIB_IPINTERFACE_ROW` má jen `NlMtu`: shoduje se se sloupcem MTU v
  `netsh interface ipv4 show subinterfaces`, ale .NET
  `IPv4InterfaceProperties.Mtu` vrací link MTU (1488 proti 1492). Idempotentní
  zápis musí cílit hodnotu čtenou týmž API, jinak živé MTU sníží.
- `Start-Process -Verb RunAs -Wait -PassThru` nechává `ExitCode` prázdný –
  instalaci dokazují EXE FileVersion, hash DLL a HKLM `DisplayVersion`.
- `powershell.exe -Command "… $_ …"` volaný z Bashu: dvojkové uvozovky rozepíšou
  `$_` na `extglob.`; celý argument dat do jednoduchých uvozovek.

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
