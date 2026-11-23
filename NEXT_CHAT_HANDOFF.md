# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.92.0`, VerifiedRelease `17.91.0`, Installed `17.91.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,94 MB, SHA256
  `4F50DB7145343AA1DEC71D08B28B8D5CBD7BB54B464A0D02AD5F1E25251F1D83`,
  HKLM `DisplayVersion=17.91.0`, EXE i RuntimeHost `17.91.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `627D87BFE4F164BC43091F5B3E3667A93C6EDE5D1AA9C1F2C5A0A120F2512ADF`,
  684 032 B (v Program Files i ve `src/SpankyhoOptimizer/Native`),
  Runtime ABI `0x000D3400`, `RuntimePolicyAbi` `0x000D1900`, crate 13.11.0.
- Commity: `d9b6893` (89), `cbbdd7a` (88), `28508e2` (86), `857c0aa` (85).

## Dávka 89 (vydáno jako 17.91.0) — skupina řádku se počítá v jádře

- Kategorie ovladače byla druhé managed počítání přes `class + " " + name`
  nad řádky, které jádro právě skládalo; nově je to 11. sloupec inventury a
  `DriverInventoryService.Classify` je pryč. Skupinu balíčku Debloateru
  rozhoduje `spanky_classify_installed_app` z názvu balíčku; `publisher` se
  v pravidle nikdy nečetl, proto zmizel.
- Parita 202/202 řádků a 179/179 názvů, 0 rozdílů. Žádné tvrzení o
  zrychlení: 0,40 µs foldu na řádek, pass 0,48 ms proti 0,59 ms – oboje pod
  rozlišením sondy. Brána 140,87 s, 24/24 + 92/92 + 43/43.

## Program: WinUI shell + Rust core

- Schválený směr: XAML a code-behind `MainWindow*` zůstávají, takže vzhled se
  nemění ani konstrukčně; veškerá logika pod shellem (Services, stavy,
  rozhodování, registry/JSON/WAL, I/O a tool-volání) jde do Rustu po
  ověřitelných dávkách s bránou a instalací.
- Nejdřív rozhodování, která už mají text v ruce (dávka 89), pak kodeky
  (povinný předpoklad: ruční strict JSON reader – crate serde_json nemá),
  nakonec orchestrace I/O. Ochranná pravidla (`PrivilegedActions`,
  `ServiceSafetyService`, `TaskSafetyService`, `IsProtectedPackageName`)
  zůstávají čitelná v managed volajícím, jádro u nich může leda rychleji
  odpovědět s managed fallbackem, ne je nahradit.

## Další krok

- Stojící pokyn: Rust ve velkých dávkách. Read strana je měřeně uzavřená
  (68, 69, 71, 75, 76, 80, 81, 82, 84-88), takže se žádné ABI neotevře,
  dokud sonda nepřekoná bod řízeného čtení.
- Co zbývá: `drivers` a `repair-scan` také běží ve zděděném toku a ušetřily by
  stejných ~350 ms, ale přišly by o tvrdé zabití child procesu (45 s / 2 min).
  Nejdřív musí existovat v-process náhrada toho zabití.
- Mutace a streamované akce zůstávají procesové záměrně – tam izolace pádu a
  zabití při timeoutu nesou užitek.
- Dluží uživatel: reálný čas otevření Debloateru po 17.91.0 a vizuální
  potvrzení bliknutí při otevírání/zavírání (17.77.0/17.78.0).

## poučení pro příště

- Optimalizuj podle toho, co proces přidá, ne jak je starý: druhá kopice
  téže aplikace v témž toku přidala jen režii. Privilegium je token, ne
  proces – `Verb=runas` se u čtecích akcí nikdy nepoužil.
- Než se něco portuje, zeptat se, proč se to vůbec vyjmenovává: dotaz na
  jednu identitu stál 0,30 ms proti 45,9 ms hledání téže identity ve výčtu
  všech uživatelů. Řádový efekt byl v řídicí vrstvě, ne v jádře, a klíče
  AppModel Repository registraci nenahradí (19 resource balíčků klíč nemá).
- „Nic už nezbylo“ lze tvrdit až po mechanickém výčtu (`grep` přes všech 68
  míst `ProcessRunner`/`PrivilegedProcessRunner` a rozlišení primární cesta ×
  `…Fallback…`), ne z paměti – teprve tento výčet našel další port (dávka 85).
- Export mutace nemá sizing mód – dotaz bez odpovědi by mutaci přesto vykonal
  a mlčel o ní; marker `-1` znamená „žádný verdikt“ (detaily 83/84 v
  auto-memory). „Předem zamítnuto, neměřit znovu“ bez sondy je nejdražší
  druh omylu: odhadovaný ztrátový port se po změření vydal jako 1,32-1,51×.
- Uzavřít kandidáta lze i aritmetikou z výrobních časů, nejen sondou: z
  `summaryMs` a `totalMs` téhož pasu dostaneš horní mez kódování. Rozhoduje
  zkompilovaná sonda s tvary vstupů z výrobní tabulky; PowerShell mikrobench
  nadhadnotí smyčku o dva řády a agregátor musí vyloučit `ageMs` a bursty
  `*SMOKE_OK`.
- `build-release.ps1` pouze přes `pwsh` 7, výstup mimo `artifacts/` (maže se),
  verdikt v `.ai-state/LAST_RELEASE_CHECKPOINT.json`. Elevaci spouštět
  `-FilePath pwsh`, ne `powershell.exe`: 5.1 prošel Readonly gate a pak ztichl
  bez instalátoru – chybějící `RELEASE_OK` je jediný důkaz, že nic nevyšlo.
- Pravidlo, které jen třídí text, se překládá jednosignálním horním foldem.
  `char::to_uppercase()` v Rustu umí i vícesignálovou expanzi (`ß` → `SS`,
  ligatura → `FI`), kdežto ordinal-ignore-case počítá s jedním znakem – bez
  omezení na jeden znak by se needle mohl narodit expanzí, které managed
  pravidlo nevěří.
- `Start-Process -Verb RunAs -Wait -PassThru` nechává `ExitCode` prázdný a
  `-WindowStyle Hidden` elevaci tiše odmítne – instalaci dokazují EXE
  FileVersion, hash DLL a HKLM `DisplayVersion`. `powershell.exe -Command`
  s `$_` z Bashu se rozepíše: data do jednoduchých uvozovek, složitější
  příkazy do `.ps1` s `-File`; pipovaný shell může lhat exit kódem.

## Neměnit

- Pravidla jsou v `AGENTS.md` (čtyři hodnoty `Never` v
  `PerformanceProfilesService` i `PowerPlanGuardService.BuildGuardScript`,
  žádná diagnostická UI, žádné živé zásahy, CoreTests 9 zdrojů / 116 testů,
  QualityTests 43). Soubory, kterých se netýkat:
  `Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`,
  `WindowsModernizerService.Part03.cs`.

## Postup cyklu

Změna → cílený důkaz (zkompilovaná sonda na `src/.../Native/*.dll` pod `pwsh`,
tvary vstupů z výrobních dat) → blok CHANGELOG **před** bránou → commit →
`build-release.ps1` pod `pwsh` 7 s výstupem mimo `artifacts` → `--silent-install`
přes UAC → EXE/HOST/DLL/HKLM → `get-live-project-state.ps1 -AsJson` → řádek 1
WORK_PROGRESS na nové Source číslo → record commit → 0 dirty.
