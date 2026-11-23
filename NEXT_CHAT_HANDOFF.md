# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.93.0`, VerifiedRelease `17.92.0`, Installed `17.92.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,95 MB, SHA256
  `EB90B3ABF96E826F43ED8802CDB63F605749C78457863DE825A37592AD2DF9ED`,
  HKLM `DisplayVersion=17.92.0`, EXE `17.92.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `C5BF61A82F050975E0444B7163773C300F3EF79107029A62DAD4A0D8AF824E3A`,
  697 344 B (v Program Files i ve `src/SpankyhoOptimizer/Native`),
  Runtime ABI `0x000D3500`, `RuntimePolicyAbi` `0x000D1900`, crate 13.12.0.
- Commity: `dc3773c` (90), `d9b6893` (89), `cbbdd7a` (88), `28508e2` (86).

## Dávka 90 (vydáno jako 17.92.0) — popisky a kodér tabulky v jádře

- `FormatValue` power hodnoty, popisek politiky přerušení, skupina zařízení
  interrupt listu a rozklad fixní tabulky `winget upgrade` (`upgrade_table.rs`)
  teď rozhodují v jádře; řízené čtení zůstává fallback. Parita 714 id ×
  hodnota / 14 politik / 29 dvojic class+name / 35 textů tabulky a 322 řádků,
  0 rozdílů; odmítnutí jsou jen neznámá id, vnořená NUL a nezakroužený
  surrogát. Brána 133,03 s, 24/24 + 92/92 + 43/43, žádné tvrzení o zrychlení.
- Dávka 89 (17.91.0, `d9b6893`): skupina řádku inventury ovladačů jako
  11. sloupec a skupina balíčku Debloateru v jádře; 202/202 a 179/179,
  0 rozdílů, oboje pod rozlišením sondy.

## Program: WinUI shell + Rust core

- Schválený směr: XAML a code-behind `MainWindow*` zůstávají, takže vzhled se
  nemění ani konstrukčně; veškerá logika pod shellem (Services, stavy,
  rozhodování, registry/JSON/WAL, I/O a tool-volání) jde do Rustu po
  ověřitelných dávkách s bránou a instalací.
- Nejdřív rozhodování, která už mají text v ruce (dávky 89, 90), pak kodeky
  (povinný předpoklad: ruční strict JSON reader – crate serde_json nemá),
  nakonec orchestrace I/O. Ochranná pravidla (`PrivilegedActions`,
  `ServiceSafetyService`, `TaskSafetyService`, `IsProtectedPackageName`)
  zůstávají čitelná v managed volajícím, jádro u nich může leda rychleji
  odpovědět s managed fallbackem, ne je nahradit.

## Další krok

- Stojící pokyn: Rust ve velkých dávkách. Read strana je měřeně uzavřená
  (68, 69, 71, 75, 76, 80, 81, 82, 84-88), takže se žádné ABI neotevře,
  dokud sonda nepřekoná bod řízeného čtení. Dalším krokem je kodek dávka 91:
  JSON(admise/resolver deníky, `DnsResolverCatalogService.ParseUpstreamSource`,
  `CleanPowerShellMessage`, `ExecutableOf`), povinný předpoklad je ruční strict
  JSON reader – crate `serde_json` nemá.
- Co zbývá: `drivers` a `repair-scan` také běží ve zděděném toku a ušetřily by
  stejných ~350 ms, ale přišly by o tvrdé zabití child procesu (45 s / 2 min).
  Nejdřív musí existovat v-process náhrada toho zabití.
- Mutace a streamované akce zůstávají procesové záměrně – tam izolace pádu a
  zabití při timeoutu nesou užitek.
- Dluží uživatel: reálný čas otevření Debloateru po 17.92.0 a vizuální
  potvrzení bliknutí při otevírání/zavírání (17.77.0/17.78.0).

## poučení pro příště

- Optimalizuj podle toho, co proces přidá, ne jak je starý: druhá kopice téže
  aplikace v témž toku přidala jen režii. Privilegium je token, ne proces –
  `Verb=runas` se u čtecích akcí nikdy nepoužil.
- Než se něco portuje, zeptej se, proč se to vůbec vyjmenovává: dotaz na jednu
  identitu stál 0,30 ms proti 45,9 ms hledání ve výčtu všech uživatelů. Řádový
  efekt byl v řídicí vrstvě; klíče AppModel Repository registraci
  nenahradí (19 resource balíčků klíč nemá).
- „Nic už nezbylo“ lze tvrdit až po mechanickém výčtu (68 míst
  `ProcessRunner`/`PrivilegedProcessRunner`, primární cesta × `…Fallback…`),
  ne z paměti – výčet našel další port (dávka 85).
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
- Sonda musí počítat odmítnutí dvojitě: kolikrát jádro neodpovědělo a kolikrát
  z toho managed cestu vůbec zajímala (`fallbackWithLabel`). Pouhé
  „diff=0, fallback=6" je slepé – za ním se skryl helper, jehož dokumentace
  slibovala prázdný text pro null pointer a implementace vrátila `None`
  (`read_bounded_utf16_units(...)?` zkrátil cestu před vlastním ošetřením).
- `Add-Type` pod `pwsh` má vlastní referenční sadu: vlastní
  `-ReferencedAssemblies` podle názvodu v ní rozbije i `List<>` a pozicový
  `record` padne na `EqualityComparer`. Výchozí sadu neměnit a v sondě používat
  běžnou `class` s konstruktorem.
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
