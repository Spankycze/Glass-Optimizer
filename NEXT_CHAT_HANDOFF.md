# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.91.0`, VerifiedRelease `17.90.0`, Installed `17.90.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,94 MB, SHA256
  `9FA98AC77472A4E5896ED27E831CEB585543C4033F5E37EE6B66F3CE0272AC67`,
  HKLM `DisplayVersion=17.90.0`, EXE i RuntimeHost `17.90.0.0`.
- Nativní jádro beze změny: `Spanky.NativeCore.dll` SHA256
  `FDE8F520B12AEE73A26B35A7F6E4B9FA1AC1833E5CDBEB7FFD247F4BDBF2BEAE`,
  680 960 B (v Program Files i ve `src/SpankyhoOptimizer/Native`),
  Runtime ABI `0x000D3300`, `RuntimePolicyAbi` `0x000D1900`, crate 13.10.0.
- Commity: `cbbdd7a` (88), `28508e2` (86), `857c0aa` (85), `fc57413` (84),
  `2cf21fa` (83).

## Dávka 88 (vydáno jako 17.90.0) — detail Debloateru bez dalšího procesu

- `apps` není v `PrivilegedActions`: klient nežádal elevaci a dětský
  `SpankyhoOptimizer.exe` jen zdědil token rodiče. Druhý proces tedy
  nepřidal právo, jen 345–374 ms startu a IPC (měřeno na dvou párech
  599/225 ms a 507/162 ms, 62 % pasu).
- Nenucený detailní požadavek jde cestou, kterou výroba už měla pro vynucené
  obnovení: čerstvý souhrn + trvalá mapa ikon; když mapa nepokryje každý
  balíček, fallback udělá týž detailní `Scan` v procesu. `GetViaWorkerAsync`
  pryč, `--worker "apps"` zůstává jako vstup CLI.
- Brána 128,27 s, `DEBLOAT_CACHE_RELEASE_SMOKE_OK`,
  `RELEASE_READONLY_CORE_GATE verified=24/24`, CoreTests 116/116,
  Quality 43/43, `NATIVE_CACHE_HIT`.

## Další krok

- Stojící pokyn: Rust ve velkých dávkách. Read strana je měřeně uzavřená
  (68, 69, 71, 75, 76, 80, 81, 82, 84-88), takže se žádné ABI neotevře,
  dokud sonda nepřekoná bod řízeného čtení.
- Co zbývá: `drivers` a `repair-scan` také běží ve zděděném toku a ušetřily by
  stejných ~350 ms, ale přišly by o tvrdé zabití child procesu (45 s / 2 min).
  Nejdřív musí existovat v-process náhrada toho zabití.
- Mutace a streamované akce zůstávají procesové záměrně – tam izolace pádu a
  zabití při timeoutu nesou užitek.
- Dluží uživatel: reálný čas otevření Debloateru po 17.90.0 a vizuální
  potvrzení bliknutí při otevírání/zavírání (17.77.0/17.78.0).

## poučení pro příště

- Optimalizuj podle toho, co proces přidá, ne jak je starý: druhá kopice
  téže aplikace v témž toku přidala jen režii. Privilegium je token, ne
  proces – `Verb=runas` se u čtecích akcí nikdy nepoužil.
- Než se něco portuje, zeptat se, proč se to vůbec vyjmenovává: dotaz na
  jednu identitu stojí 0,30 ms, kdežto hledání téže identity ve výčtu všech
  uživatelů 45,9 ms. Řádový efekt byl v řídicí vrstvě, ne v jádře.
- Klíče AppModel Repository nejsou registrace: 19 registrovaných resource
  balíčků klíč nemá a 94 klíčů přežívá bez registrace. Doména, na které
  závisí verdikt o odebrání, se musí porovnat s produkční množinou identit.
- „Nic už nezbylo“ lze tvrdit až po mechanickém výčtu (`grep` přes všech 68
  míst `ProcessRunner`/`PrivilegedProcessRunner` a rozlišení primární cesta ×
  `…Fallback…`), ne z paměti – teprve tento výčet našel další port (dávka 85).
- Export mutace nemá sizing mód – dotaz bez odpovědi by mutaci přesto vykonal
  a mlčel o ní; marker `-1` znamená „žádný verdikt“ (detaily 83/84 v
  auto-memory). „Předem zamítnuto, neměřit znovu“ bez sondy je nejdražší
  druh omylu: odhadovaný ztrátový port se po změření vydal jako 1,32-1,51×.
- Uzavřít kandidáta lze i aritmetikou z výrobních časů, nejen sondou: z
  `summaryMs` a `totalMs` téhož pasu dostaneš horní mez kódování (≤ 7 ms ze
  62 ms), která je pod publikovatelným prahem. Mikrobenchmark v PowerShellu
  nadhadnotí smyčku o dva řády; rozhoduje zkompilovaná sonda s tvary vstupů
  z výrobní tabulky, agregátor musí vyloučit `ageMs` a `*SMOKE_OK` bursty.
- `build-release.ps1` pouze přes `pwsh` 7, výstup mimo `artifacts/` (maže se),
  verdikt v `.ai-state/LAST_RELEASE_CHECKPOINT.json`.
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
