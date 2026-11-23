# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.90.0`, VerifiedRelease `17.89.0`, Installed `17.89.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,94 MB, SHA256
  `001949BBFDF2D99F5B72A1F06E1EEBC65620B8D96A923A2B2B03CCF948553F33`,
  HKLM `DisplayVersion=17.89.0`, EXE i RuntimeHost `17.89.0.0`.
- Nativní jádro beze změny: `Spanky.NativeCore.dll` SHA256
  `FDE8F520B12AEE73A26B35A7F6E4B9FA1AC1833E5CDBEB7FFD247F4BDBF2BEAE`,
  680 960 B (v Program Files i ve `src/SpankyhoOptimizer/Native`),
  Runtime ABI `0x000D3300`, `RuntimePolicyAbi` `0x000D1900`, crate 13.10.0.
- Commity: `28508e2` (dávka 86), `857c0aa` (85), `fc57413` (84),
  `2cf21fa` (83), `af030b8` (82).

## Dávka 86 (vydáno jako 17.89.0) — Debloater se ptá na jednu identitu

- Odebrání balíčku dvakrát vyjmenovávalo všechny balíčky všech uživatelů,
  aby odpovědělo stav jedné identity (ověření cíle na privilegovaném prahu
  a read-back). Nyní `InstalledAppService.FindRegisteredPackage` /
  `IsPackageRegistered` přes `FindPackage(fullName)` /
  `FindPackageForUser(sid, fullName)`; stejný zdroj používá
  `IsPackageInstalledAsync` i `WorkerMutationService.RemovePackageAsync`.
- `devtools/probe-package-lookup-parity.ps1`: 398 identit, 0 rozdílů, 0 chyb –
  registrace i klíče AppModel Repository (včetně 94 bez registrace, což je
  stav po odebrání), 80 jmen, která nikdy neexistovala, 100 jmen v jiných
  písmenech. 45,9 ms výčet proti 0,30 ms dotaz (154×), 6,6 ms proti 0,33 ms
  pro aktuálního uživatele (20×).
- Detekce DWORD tweaků čte jeden dotaz místo dvou (typ nese návratová
  hodnota): `devtools/probe-tweak-detect-native.ps1` na 168 řádcích výrobní
  tabulky 0 rozdílů verdiktů, 1,75 → 1,40 ms = 1,25×. Nativní čtení jedné
  hodnoty 0,56× – řízená cesta drží rodiče, proto zůstává managed.
- CoreTests 116/116, QualityTests 43/43, brána 140,85 s.

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je měřeně
  uzavřená (68, 69, 71, 75, 76, 80, 81, 82, 84, 85, 86) a v davce 87 ji
  doplnilo i uzavření JSON kodeku trvalých cache: `DEBLOAT_DETAIL_FAST_REFRESH
  summaryMs=55 totalMs=62` obsahuje čtení 41 KB souhrnu i 14 KB mapy log,
  tedy kodek s čtením dohromady ≤ 7 ms z pasu – pod prahem pro vydání.
- Jediná zbylá položka s řádovým efektem není port: priviligovaný detailní pas
  Debloateru je p50 727 ms, scan uvnitř workeru 162-225 ms ⇒ spuštění procesu
  a IPC 293-416 ms (40 % pasu). Zkrátit to znamená stálého privilegovaného
  hosta, tedy rozhodnutí o bezpečnostním modelu od zadavatele.
- Debloater je jinak změřený a uzavřený: nejdražší je inventura
  (`worker inventory` P50 739 ms / `local inventory` P50 196-356 ms) a otázka
  „je ještě registrovaný“ už používá cílený dotaz (86).
- Dluží uživatel: vizuální potvrzení bliknutí při otevírání/zavírání
  (17.77.0/17.78.0) – na dálko se změřit nedá.

## poučení pro příště

- Než se něco portuje, zeptat se, proč se to vůbec vyjmenovává: dotaz na
  jednu identitu stojí 0,30 ms, kdežto hledání téže identity ve výčtu všech
  uživatelů 45,9 ms. Řádový efekt byl v řídicí vrstvě, ne v jádře.
- Klíče AppModel Repository nejsou registrace: 19 registrovaných resource
  balíčků klíč nemá a 94 klíčů přežívá bez registrace (18 ani neexistuje na
  disku). Doména, na které závisí verdikt o odebrání, se musí porovnat s
  produkční množinou identit, ne jen s „typem, který se maže".
- „Nic už nezbylo“ lze tvrdit až po mechanickém výčtu (`grep` přes všech 68
  míst `ProcessRunner`/`PrivilegedProcessRunner` a rozlišení primární cesta ×
  `…Fallback…`), ne z paměti – teprve tento výčet našel další port (dávka 85).
- Export mutace nemá sizing mód – dotaz bez odpovědi by mutaci přesto vykonal a
  mlčel o ní; marker `-1` znamená „žádný verdikt“ (detaily 83/84 v auto-memory).
- „Předem zamítnuto, neměřit znovu“ bez sondy je nejdražší druh omylu:
  odhadovaný ztrátový port se po změření vydal jako 1,32-1,51× (17.87.0).
  Zamítnutí musí stát na čase dvou implementací. Odchýleninu lze oznámit jen
  takovou, kterou má i nástroj sám na svědomí.
- Sonda přepisuje přesnou signaturu exportu (`isize`, kladné = zapsaných bajtů,
  záporné = potřebná velikost) a používá production `DecodeCell` (caret
  escapování `^^ ^I ^J ^M ^Z`). Pasy se nesmí míchat: produkční cesta běží
  první, každý pas potřebuje čerstvý `Fill()`, `GC.GetTotalAllocatedBytes`
  je per-thread. Odmítnutí bez elevace je důkaz, ne šum – obě cesty musejí
  vrátit tutýž Win32 kód.
- Uzavřít kandidáta lze i aritmetikou z výrobních časů, nejen sondou: z
  `summaryMs` a `totalMs` téhož pasu dostaneš horní mez kódování (≤ 7 ms ze
  62 ms), která je pod publikovatelným prahem.
- Mikrobenchmark v PowerShellu nadhadnotí smyčku o dva řády; rozhoduje
  zkompilovaná sonda s tvary vstupů z výrobní tabulky, agregátor musí vyloučit
  `ageMs`.
- `build-release.ps1` pouze přes `pwsh` 7, výstup mimo `artifacts/` (maže se),
  verdikt v `.ai-state/LAST_RELEASE_CHECKPOINT.json`.
- `Start-Process -Verb RunAs -Wait -PassThru` nechává `ExitCode` prázdný a
  `-WindowStyle Hidden` elevaci tiše odmítne – instalaci dokazují EXE
  FileVersion, hash DLL a HKLM `DisplayVersion`, u sondy řádek `ADMIN True`.
  `powershell.exe -Command "… $_ …"` z Bashu se rozepíše: data do jednoduchých
  uvozovek, složitější příkazy do `.ps1` s `-File`; pipovaný shell může lhat
  exit kódem, proto ověřit i text výstupu.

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
