# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` v 07:10)

- Source `17.81.0`, VerifiedRelease `17.80.0`, Installed `17.80.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,93 MB, SHA256
  `24A6045922445B6334B072C4EF721985580BF91A543780B3560523EA0A794BCE`,
  HKLM `DisplayVersion=17.80.0`, EXE `17.80.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`,
  667 648 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer` (dávky 76 i 77 měnily jen C#).
  Runtime ABI `0x000D2F00`, `RuntimePolicyAbi` `0x000D1900`, crate 13.9.0.
- Commity: `0ae0184` (dávka 77), `fe989dd` (76), `9435015` (75),
  `8c3d8a6`+`51c5dff` (74), `0a5441a` (73).

## Dávka 77 (vydáno jako 17.80.0) – memoizace složení bez diakritiky

- `DebloatSearch.Normalize` drží memozi složených textů (limit 4096,
  vyprázdnění při přeplnění). Důvod: filtr seznamu i dialog výběru skládaly při
  každém klávesi tři pole všech stovek řádků znovu.
- Sonda na výrobním tvaru (300 × 3 × 7): parita verdiktů 2 100/2 100,
  0,49 ms a 235 543 B na kláves → 0,07-0,09 ms a ~6 B (5,2-6,7×,
  41 220× méně alokací). Brána 124,84 s, CoreTests 116/116, QualityTests 43/43.
- Není to port: přes FFI by se jen kopírovaly texty. Veřejné API
  (`Normalize`, `Contains`) i chování filtru zůstaly stejné.

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je měřeně
  uzavřená (68 zdroj, 69 produkční časy, 71 davkové procesy, 75 zbylí
  kandidáti, 76 nástrojová strana DF/MTU) a alokační dluh ve filtru Debloateru
  je splacen (77). Zůstává Debloater/GTweak jako celek, který uživatel nechal
  pořadím úplně na konec.
- Debloater opatrně: strážné brány, čtecí cesty a ochranná omezení zůstanou,
  žádné živé odinstalace ani plošné vypínání služeb.
- Volitelné, potřebuji pokyn: zápis `SitePrefixLength=0` v
  `spanky_try_set_interface_mtu` (jedna ne-idempotentní legacy hodnota na živém
  IPv4 rozhraní), jinak zůstává `MtuOptimizerService` na IPv4 větvi nefunkční.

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
`build-release.ps1` pod `pwsh` 7, výstup mimo `artifacts` (tee do `%TEMP%`) →
`--silent-install` přes UAC → EXE/DLL/HKLM kontrola →
`get-live-project-state.ps1 -AsJson` → commit record → 0 dirty.
