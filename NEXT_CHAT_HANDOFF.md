# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` v 08:30)

- Source `17.82.0`, VerifiedRelease `17.81.0`, Installed `17.81.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,93 MB, SHA256
  `F2201519E165D53AEE6D5690C00AEF1E7C3280B3DCDC41AB615B963777BFE039`,
  HKLM `DisplayVersion=17.81.0`, EXE `17.81.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `12841E90554DF3CA48F7591D7AC8FF12B1D9066DC61AC06CC2EFCFFECDB9CD5E`,
  667 648 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer` (dávka 78 měnila Rust; předtím
  `7473440E…21C5`). Runtime ABI `0x000D2F00`, `RuntimePolicyAbi` `0x000D1900`,
  crate 13.9.0.
- Commity: `642d200` (dávka 78), `0ae0184` (77), `fe989dd` (76),
  `9435015` (75), `8c3d8a6`+`51c5dff` (74).

## Dávka 78 (vydáno jako 17.81.0) – IPv4 MTU se nativně zapíše

- `spanky_try_set_interface_mtu` pro AF_INET dosud selhal vždy:
  `GetIpInterfaceEntry` vrací mrtvé legacy pole `SitePrefixLength` jako 64 a
  `SetIpInterfaceEntry` hodnotu nad 32 odmítá chybou 87. Při zápisu se pro
  IPv4 posílá nula, což je dokumentovaná hodnota nepodporovaného pole.
- Důkaz zvýšenou idempotentní sondou `devtools/probe-mtu-set-native-fix.ps1`:
  Ethernet index 9, IPv4 `set_rc=1`, 1492 před i po, read-back týmž API;
  IPv6 `set_rc=1`, 1488. Před opravou `set_rc=0` / chyba 87.
- ABI i podpis exportu neměněné, DLL přeložené znovu a commitnuté. Brána
  141,21 s, CoreTests 116/116 (24 v bráně), QualityTests 43/43.

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je měřeně
  uzavřená (68 zdroj, 69 produkční časy, 71 davkové procesy, 75 zbylí
  kandidáti, 76 nástrojová strana DF/MTU), alokační dluh ve filtru Debloateru
  je splacen (77) a IPv4 zápis MTU zprovozněn (78). Zůstává Debloater/GTweak
  jako celek, který uživatel nechal pořadím úplně na konec.
- Debloater opatrně: strážné brány, čtecí cesty a ochranná omezení zůstanou,
  žádné živé odinstalace ani plošné vypínání služeb.
- Dluží uživatel: vizuální potvrzení bliknutí při otevírání/zavírání
  (17.77.0/17.78.0) – na dálko se změřit nedá.

## poučení pro příště

- Mikrobenchmark v PowerShellu nadhadnotí smyčku o dva řády (fold vyšel 92 µs,
  zkompilované C# 0,54 ms na průchod 900 řádků × 3 poli); rozhodovat musí
  zkompilovaná sonda. Agregátor markerů musí vyloučit `ageMs` – je to stáří
  cache, ne čas práce.
- A/B sonda musí brát tvary vstupů z výrobní tabulky (počty jmen, počty řádků),
  ne z volitelné sondy; rozdíl N=2 proti N=4 už zde otočil verdikt.
- `build-release.ps1` pouze přes `pwsh` 7. Pod `powershell.exe` 5.1 selže na
  `[Convert]::FromHexString` a nevznikne žádný instalátor.
- Odstranění logovací věty bez složených závorek pod `if` změní sémantiku – `if`
  si vezme následující příkaz; kompilátor nevaruje a chytila to jen smoke.
- Pozadí třídy okna (ne obsah `Gridu`) rozhoduje bliknutí před prvním XAML
  vykreslením a `hbrBackground` je sdílená pro všechna okna – idempotence se
  testuje nad hodnotou třídy, ne nad handlem. Stejných řádků v logu je víc, aniž
  by se v jednom procesu opakovaly: `LogService` zapisuje bez PID.
- Brána maže `artifacts/`, tudíž `> soubor` ani `| tee` do něj ztratí celý log;
  logovat mimo `artifacts` (např. `%TEMP%`). Verdikt je v
  `.ai-state/LAST_RELEASE_CHECKPOINT.json` (`outcome=OK`, `builtVersion`),
  `RELEASE_OK` a `RELEASE_PERF_HISTORY_OK … totalMs=` jen ve stdoutu.
- `MIB_IPINTERFACE_ROW` má jen `NlMtu` (≡ sloupec MTU v `netsh … show
  subinterfaces`), kdežto .NET `IPv4InterfaceProperties.Mtu` vrací link MTU
  (1488 proti 1492) – idempotentní cíl musí být čten týmž API.
- `Start-Process -Verb RunAs -Wait -PassThru` nechává `ExitCode` prázdný –
  instalaci dokazují EXE FileVersion, hash DLL a HKLM `DisplayVersion`.
- `powershell.exe -Command "… $_ …"` volaný z Bashu: dvojkové uvozovky rozepíšou
  `$_` na `extglob.`; celý argument dat do jednoduchých uvozovek. Stejně tak
  vnořené `\"…\"` v `-Command` rozbijí interpretaci – raději dočasný `.ps1`.
- Důkaz mutace nemusí měnit nastavení: sonda přečte cílovou hodnotu a zapíše
  tutouž (idempotentní zápis). Tady to ale samo nestačilo – řádek musí projít
  validací `SetIpInterfaceEntry`, proto se legacy `SitePrefixLength` zapsal na 0
  (ne-idempotentní zásah, schválený uživatelem).
- `MSB3030` při publish RuntimeHostu v bráně není selhání:
  `RELEASE_HOST_SAFE_RETRY` dostaví project references a brána dokončí;
  verdikt počítá z `RELEASE_OK` a `LAST_RELEASE_CHECKPOINT.json`.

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
`build-release.ps1` pod `pwsh` 7, výstup mimo `artifacts` (tee do `%TEMP%`) →
`--silent-install` přes UAC → EXE/DLL/HKLM kontrola →
`get-live-project-state.ps1 -AsJson` → commit record → 0 dirty.
