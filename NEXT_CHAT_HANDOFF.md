# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` v 09:39)

- Source `17.85.0`, VerifiedRelease `17.84.0`, Installed `17.84.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,93 MB, SHA256
  `2655726A27F6F760E29D99AFBACC6BFC72B8BADEBAE9377B4BF05E040FD3B6AC`,
  HKLM `DisplayVersion=17.84.0`, EXE i RuntimeHost `17.84.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `12841E90554DF3CA48F7591D7AC8FF12B1D9066DC61AC06CC2EFCFFECDB9CD5E`,
  667 648 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer` (dávka 81 jen C#, export už byl
  vydaný). Runtime ABI `0x000D2F00`, `RuntimePolicyAbi` `0x000D1900`,
  crate 13.9.0.
- Commity: `fb0bab9` (dávka 81), `a2559f4` (80), `64e2116` (79), `642d200` (78),
  `0ae0184` (77).

## Dávka 81 (vydáno jako 17.84.0) – kořen balíčku z AppModel Repository

- Maršalování `Package.InstalledLocation` stálo ~0,85 ms na balíček, tedy
  68-85 ms teplý a 114-138 ms studený nad 81 pending balíčky.
- Deployment service pamatuje kořen v `HKCU\…\AppModel\Repository\Packages\
  <PackageFullName>` (hodnota `PackageRootFolder`); klíč sedí přesně na
  `FullName`. Čte se už vydaným exportem `spanky_read_registry_value_utf8`,
  žádné nové ABI.
- Guard `AppxManifest.xml` existuje: 2 balíčky (Edge Stable, shell link
  Notepad++) mají v reposáři adresář mimo `WindowsApps` a ty fallbackují na
  projekci. Přijatých rozdílů 0, parita výsledných ikon 81/81, sonda teplý
  68-85 → 1 ms a studený 114-138 → 10-24 ms. Produkce: miss pasáž 249 →
  209 ms, hits pasáž beze změny.
- `DisplayName` z reposáře se nepoužívá – proti projekci 0/113 shod (81
  prázdných, 32 ve tvaru `@{…?ms-resource://…}`), jména zůstávají na
  resource mapě.
- Brána 134,89 s, CoreTests 116/116, QualityTests 43/43, DLL beze změny.

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je měřeně
  uzavřená (68 zdroj, 69 produkční časy, 71 davkové procesy, 75 zbylí
  kandidáti, 76 nástrojová strana, 80 dvojí čtení, 81 kořen balíčku),
  alokační dluh ve filtru Debloateru je splacen (77) a IPv4 zápis MTU
  zprovozněn (78). V miss pasáži Debloateru zbývá ~209 ms a drží je
  `DisplayName`/`PublisherDisplayName` z resource mapy (~2,3 ms/bal) a psaní
  na disk – obojí bez přenositelného C-ABI tvaru. Z GTweaku/Debloateru
  nezbývá přenositelný povrch; `PackageManager` mutace zůstávají řízené.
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
  vykreslením; `hbrBackground` je sdílený pro všechna okna ⇒ idempotence se
  testuje nad hodnotou třídy, ne nad handlem.
- Brána maže `artifacts/` ⇒ log mimo něj (např. `%TEMP%`); verdikt je v
  `.ai-state/LAST_RELEASE_CHECKPOINT.json` (`outcome`, `builtVersion`),
  `RELEASE_OK` a `RELEASE_PERF_HISTORY_OK … totalMs=` jen ve stdoutu.
- `Start-Process -Verb RunAs -Wait -PassThru` nechává `ExitCode` prázdný –
  instalaci dokazují EXE FileVersion, hash DLL a HKLM `DisplayVersion`.
- `powershell.exe -Command "… $_ …"` volaný z Bashu: dvojkové uvozovky rozepíšou
  `$_` na `extglob.`, vnořené `\"…\"` rozbijí interpretaci – data do jednoduchých
  uvozovek, složitější příkazy do dočasného `.ps1` s `-File`.
- WinRT projekce `Package` necacheuje čtené vlastnosti: `InstalledLocation.Path`
  stál ~0,85 ms na přístup i v teplém stavu, kdežto `Logo.LocalPath` a `Id.*`
  jsou zdarma. Vlastnost se má vyčíst jednou a předat řetězcem.
- Deployment service zanechává hotové odpovědi v `HKCU\…\AppModel\Repository\
  Packages\<PackageFullName>` (`PackageRootFolder`, `DisplayName`). Kořen se
  jím dá nahradit za 1 ms teplý, `DisplayName` ne – 0/113 shod s projekcí.
  Hodnota se smí vzít jen s guardem na soubor, který v pravém kořeni musí být
  (`AppxManifest.xml`); bez guardu by link balíčky ukázaly mimo store.
- Samostatná sonda pojmenuje projekovaný typ jako
  `Windows.ApplicationModel.Package`, ne `Windows.Management.Deployment.Package`
  – jinak CS0234. Z Bashu `dotnet build src/…csproj` s `…$o…` v `-Command`
  rozepiše proměnnou; složitější příkazy vždy do `.ps1` s `-File`.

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
