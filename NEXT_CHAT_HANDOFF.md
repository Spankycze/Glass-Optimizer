# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` v 09:12)

- Source `17.84.0`, VerifiedRelease `17.83.0`, Installed `17.83.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,93 MB, SHA256
  `A1E29401D0A676156F14381AF8F7111B16CB982060E21E8E73C999F9E81E0D5B`,
  HKLM `DisplayVersion=17.83.0`, EXE `17.83.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `12841E90554DF3CA48F7591D7AC8FF12B1D9066DC61AC06CC2EFCFFECDB9CD5E`,
  667 648 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer` (dávka 78 měnila Rust, 79 nástroje,
  80 jen C#). Runtime ABI `0x000D2F00`, `RuntimePolicyAbi` `0x000D1900`,
  crate 13.9.0.
- Commity: `a2559f4` (dávka 80), `64e2116` (79), `642d200` (78),
  `0ae0184` (77), `fe989dd` (76).

## Dávka 80 (vydáno jako 17.83.0) – kořen balíčku se čte jednou

- `PlanLogos` četla `Package.InstalledLocation` dvakrát na balíček (rebase
  uložené cesty a manifest fallback) a `Package.Id` podruhé. WinRT projekce
  vlastnosti necacheuje – každý přístup znovu marshalluje `StorageFolder`.
- Sonda nad 113 balíčky bez filtru (výrobní jich nechává 81), tvar výrobní
  miss pasáže: 165 → 97 ms teplý (1,70x), 275 → 191 ms studený (1,44x),
  alokace 495 096 → 338 128 B, verdikty 0 rozdílů ze 113 cest.
- Produkce: `logoMisses=81 ms=249` proti 291/298 ms před instalací; hits
  pasáž (132-164 ms) se nemění, tam se nic nečte.
- Port do Rustu u logo inventury zamítnut měřením: přenositelná část (disk)
  je 1 ms teplý / 5 ms studený a sken mapy 0-2 ms, `spanky_get_file_metadata`
  × 113 = 1 ms proti managed `File.Exists` 1 ms.
- Brána 134,28 s, CoreTests 116/116, QualityTests 43/43, DLL beze změny.

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je měřeně
  uzavřená (68 zdroj, 69 produkční časy, 71 davkové procesy, 75 zbylí
  kandidáti, 76 nástrojová strana, 80 logo inventura), alokační dluh ve filtru
  Debloateru je splacen (77) a IPv4 zápis MTU zprovozněn (78). Z
  GTweaku/Debloateru nezbývá přenositelný povrch – WinRT `Package` a
  `PackageManager` mutace zůstávají řízené.
- Debloater opatrně: strážné brány, čtecí cesty a ochranná omezení zůstanou,
  žádné živé odinstalace ani plošné vypínání služeb.
- Dluží uživatel: vizuální potvrzení bliknutí při otevírání/zavírání
  (17.77.0/17.78.0) – na dálko se změřit nedá.

## poučení pro příště

- Mikrobenchmark v PowerShellu nadhadnotí smyčku o dva řády; rozhodovat musí
  zkompilovaná sonda. Agregátor markerů musí vyloučit `ageMs` – je to stáří
  cache, ne čas práce.
- A/B sonda musí brát tvary vstupů z výrobní tabulky (počty jmen, počty řádků),
  ne z volitelné sondy; rozdíl N=2 proti N=4 už zde otočil verdikt.
- `build-release.ps1` pouze přes `pwsh` 7. Pod `powershell.exe` 5.1 selže na
  `[Convert]::FromHexString` a nevznikne žádný instalátor.
- Odstranění logovací věty bez složených závorek pod `if` změní sémantiku – `if`
  si vezme následující příkaz; kompilátor nevaruje a chytila to jen smoke.
- Pozadí třídy okna (ne obsah `Gridu`) rozhoduje bliknutí před prvním XAML
  vykreslením; `hbrBackground` je sdílená pro všechna okna, takže idempotence
  se testuje nad hodnotou třídy, ne nad handlem.
- Brána maže `artifacts/` ⇒ log mimo něj (např. `%TEMP%`); verdikt je v
  `.ai-state/LAST_RELEASE_CHECKPOINT.json` (`outcome`, `builtVersion`),
  `RELEASE_OK` a `RELEASE_PERF_HISTORY_OK … totalMs=` jen ve stdoutu.
- `MIB_IPINTERFACE_ROW` má jen `NlMtu` (≡ sloupec MTU v `netsh … show
  subinterfaces`), kdežto .NET `IPv4InterfaceProperties.Mtu` vrací link MTU
  (1488 proti 1492) – cíl se musí číst týmž API, jakým se zapisuje.
- `Start-Process -Verb RunAs -Wait -PassThru` nechává `ExitCode` prázdný –
  instalaci dokazují EXE FileVersion, hash DLL a HKLM `DisplayVersion`.
- `powershell.exe -Command "… $_ …"` volaný z Bashu: dvojkové uvozovky rozepíšou
  `$_` na `extglob.`, vnořené `\"…\"` rozbijí interpretaci – data do jednoduchých
  uvozovek, složitější příkazy do dočasného `.ps1` s `-File`.
- Důkaz mutace nemusí měnit nastavení: sonda přečte a zapíše tutouž hodnotu.
  Tady to nestačilo – řádek musí projít validací `SetIpInterfaceEntry`, proto
  se legacy `SitePrefixLength` zapsal na 0 (zásah schválený uživatelem).
- WinRT projekce `Package` necacheuje čtené vlastnosti: `InstalledLocation.Path`
  stál ~0,85 ms na přístup i v teplém stavu, kdežto `Logo.LocalPath` a `Id.*`
  jsou zdarma. Dvojí čtení téhož balíčku (rebase + manifest fallback) bylo
  dražší než veškerá práce na disku – vlastnost se má vyčíst jednou a předat
  řetězcem.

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
