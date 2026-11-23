# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` po bráně)

- Source `17.89.0`, VerifiedRelease `17.88.0`, Installed `17.88.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,94 MB, SHA256
  `CE135E3E639E9EC40BBB49C25E36FC8BADBEE2A073ADDACCE4729151AC4D84D8`,
  HKLM `DisplayVersion=17.88.0`, EXE `17.88.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `FDE8F520B12AEE73A26B35A7F6E4B9FA1AC1833E5CDBEB7FFD247F4BDBF2BEAE`,
  680 960 B, stejné v `src/SpankyhoOptimizer/Native` i v Program Files.
  Runtime ABI `0x000D3300`, `RuntimePolicyAbi` `0x000D1900`, crate 13.10.0.
- Commity: `857c0aa` (dávka 85), `fc57413` (84), `2cf21fa` (83),
  `af030b8` (82), `a2559f4` (80).

## Dávka 85 (vydáno jako 17.88.0) – tabulka aliasů bez powercfg.exe

- `powercfg /aliases` bylo poslední primární čtení přes proces na cestě
  nativních power zápisů; mapa rozhoduje, zda `Power*ValueIndex` vůbec dostane
  GUID. Nyní odpovídá `spanky_get_power_alias_rows_utf8` (33 řádků, 1 621 B),
  nástroj zůstává fallback.
- Sonda `devtools/probe-power-alias-native.ps1`: 33/33 symbolů, 0 rozdílů,
  token→GUID 15/15, brána kapacity `-1621`; 58,8 ms proti 7,58 µs = **7 757×**.
  Detaily a čítače jsou v `WORK_PROGRESS.md`.

## Další krok

- Závěr „dávka 84 je předem zamítnutá, neměřit znovu“ pocházel z odhadu bez
  sondy a byl nesprávný – vydala se jako 17.87.0. Totéž platilo o alias
  tabulce, kterou mechanická inventura našla jako jediné zbylé primární čtení.
- Inventura všech 68 volání `ProcessRunner`/`PrivilegedProcessRunner` je
  hotová: zbylá místa jsou buď explicitní `…Fallback…` cesty, nebo mutace
  nástrojem (`winget` produkt, `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/
  `netsh`/`pnputil`/`bcdedit` servisní zásah, `tar -tf` guard před extrakcí
  ovladačů, `whoami /groups` ověření tokenu, `GTweakLocalScriptService`
  spouští skripty uživatele). Registry mutace zůstávají na trvanlivém zápisu
  (6,7 µs proti 1 550 µs za zápis souboru).
- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je měřeně
  uzavřená (68, 69, 71, 75, 76, 80, 81, 82, 84, 85); další smysl má jen dávka
  s řádovým efektem – inventurní pas `debloat.log` má rozptyl 41-53 ms.
- Debloater opatrně a až úplně nakonec: strážné brány, čtecí cesty a ochranná
  omezení zůstanou, žádné živé odinstalace ani plošné vypínání služeb.
- Dluží uživatel: vizuální potvrzení bliknutí při otevírání/zavírání
  (17.77.0/17.78.0) – na dálko se změřit nedá.

## poučení pro příště

- „Nic už nezbylo“ lze tvrdit až po mechanickém výčtu (`grep` přes všech 68
  míst `ProcessRunner`/`PrivilegedProcessRunner` a rozlišení primární cesta ×
  `…Fallback…`), ne z paměti – teprve tento výčet našel další port (dávka 85).
- Export mutace nemá sizing mód: dotaz, který nemůže dostat odpověď, by mutaci
  přesto vykonal a o ní mlčel. Měřeno – práce proběhla dvakrát a druhý řádek
  lhal `applied=0`, proto se kapacita řádku kontroluje před prvním openem.
- „Předem zamítnuto, neměřit znovu“ bez sondy je nejdražší druh omylu:
  odhadovaný ztrátový port se po změření naopak vydal jako 1,32-1,51× a vyšel
  jako 17.87.0. Zamítnutí musí stát na čase dvou implementací, ne na
  interpretaci exit kódu nástroje.
- Odchýleninu lze oznámit jen takovou, kterou má i nástroj sám na svědomí (od 259/260 znaků celé cesty `compact` přestane
  postupovat). Cokoli jiného nechť zůstane počítáno jako nevysvětlený rozdíl,
  jinak pravidlo skryje chybu portu – přesně takto se ukázal uzel spojení.
- Sonda musí přepisovat přesnou signaturu exportu (`isize`, klady = zapsaných
  bajtů, záporné = potřebná velikost); vymyšlené `out int needed` vypadá jako
  chyba jádra, protože vrátí nulu.
- U mutací se parita dokazuje bez ztráty: sweep jen nad položkami, které nic
  neztratí (kanály s `RecordCount = 0`). Odmítnutí bez elevace jsou důkaz,
  ne šum – obě cesty musejí vrátit tutýž Win32 kód.
- Návratový marker `-1` spotřebovává jednu hodnotu oboru, proto se Win32 kód
  nad `i32::MAX` saturuje, jinak by odmítnutí vypadalo jako „já neodpověděl“.
- `compact.exe` tiskne vždy anglicky a tisícnásobník s nerobylnou mezerou, proto
  se jeho text neparší; `FSCTL_GET_COMPRESSION` normalizuje DEFAULT na 2, takže
  se v jádře stav 1 nesmí ukládat.
- Pasy sondy se nesmí míchat: projekce maršalovaná v předchozím pasu zlevní
  ten následující, každý pas potřebuje vlastní čerstvý `Fill()` a pro studené
  číslo musí produkční cesta běžet jako první. `GC.GetTotalAllocatedBytes` je
  per-thread, v paralelním pasu neměří nic použitelného.
- Buněčný formát exportů je caret escapovaný (`^^ ^I ^J ^M ^Z`), ne backslash,
  a sonda musí použít tutýž `DecodeCell` jako production.
- Mikrobenchmark v PowerShellu nadhadnotí smyčku o dva řády; rozhodovat musí
  zkompilovaná sonda s tvary vstupů z výrobní tabulky a agregátor musí vyloučit
  `ageMs`.
- `build-release.ps1` pouze přes `pwsh` 7; výstup mimo `artifacts/` (maže se),
  verdikt je v `.ai-state/LAST_RELEASE_CHECKPOINT.json`.
- `Start-Process -Verb RunAs -Wait -PassThru` nechává `ExitCode` prázdný –
  instalaci dokazují EXE FileVersion, hash DLL a HKLM `DisplayVersion`.
  `powershell.exe -Command "… $_ …"` z Bashu se rozepíše – data do jednoduchých
  uvozovek, složitější příkazy do `.ps1` s `-File`; pipovaný shell může hlásit
  matoucí exit kód, proto vždy ověřit i text výstupu.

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

Změna → cílený důkaz (zkompilovaná sonda na `src/.../Native/*.dll` pod `pwsh`,
tvary vstupů z výrobních dat) → blok CHANGELOG **před** bránou → commit →
`build-release.ps1` pod `pwsh` 7 s výstupem mimo `artifacts` → `--silent-install`
přes UAC → EXE/HOST/DLL/HKLM → `get-live-project-state.ps1 -AsJson` → řádek 1
WORK_PROGRESS na nové Source číslo → record commit → 0 dirty.
