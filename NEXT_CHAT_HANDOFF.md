# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` v 10:50)

- Source `17.87.0`, VerifiedRelease `17.86.0`, Installed `17.86.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,94 MB, SHA256
  `E1610065431CEFF569A6E2F07B7A233EC96401847B0FA2EBA5E92483A40B346A`,
  HKLM `DisplayVersion=17.86.0`, EXE i RuntimeHost `17.86.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `46305DB3970DC964ABB501E5EEB9AB268182096D4501E8E4649A98392B2AB6BD`,
  669 696 B, stejné v `src/SpankyhoOptimizer/Native` i v Program Files.
  Runtime ABI `0x000D3100`, `RuntimePolicyAbi` `0x000D1900`, crate 13.9.0.
- Commity: `2cf21fa` (dávka 83), `af030b8` (82), `ea3aa72`+`fb0bab9` (81),
  `a2559f4` (80), `64e2116` (79).

## Dávka 83 (vydáno jako 17.86.0) – Event Log se maže bez procesu

- Dávka 66 převedla výčet kanálů, ale mazání zůstával jeden `wevtutil.exe cl`
  na kanál – úklid stál stovky spuštění. `wevtutil cl` bez `/bu:` je jediné
  `EvtClearLog(None, channel, NULL, 0)`; nový export `spanky_clear_event_log`
  volá tutéž API a vrací Win32 verdikt jako číslo.
- Fail-closed: `-1` = „neodpověděl jsem“ (prázdné jméno, NUL, >255 jednotek) →
  wrapper vrací `false` a fallback na nástroj zůstává; odmítnutí se nikdy
  nepočítá jako vymazaný log. `EvtClearLog` blokuje v log službě, proto běží
  mimo volající vlákno, stejně jako proces dříve.
- Sonda `devtools/probe-event-log-clear-native.ps1`: 317 kanálů s
  `RecordCount = 0`, 0 rozdílů ve verdiktu, 315/315 stejný kód 5 bez elevace,
  150 ms proti 4 181 ms = 27,94× a o 317 procesů méně.

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read strana je měřeně
  uzavřená (68, 69, 71, 75, 76, 80, 81, 82) a dávkou 83 i poslední spravovaný
  subprocess-loop. Zbylé nástrojové cesty nejsou kandidáti portu: `winget` je
  produkt (75 zamítlo `--version` paritu), `dism`/`sfc`/`takeown`/`icacls`/
  `netsh` servisní a firewall/DNS mutace, `tar` výčet je guard před extrakcí
  ovladačů, `whoami /groups` jen ověřuje token v smoke testu,
  `GTweakLocalScriptService` spouští skripty uživatele. Registry mutace zůstávají
  na trvanlivém zápisu (6,7 µs zápis proti 1 550 µs zápis souboru).
- Dál má smysl jen dávka s řádovým efektem: produkční `debloat.log` má na
  inventurním pasu rozptyl 41-53 ms, takže ~10 ms v něm neověřím – důkaz musí
  zůstat v kompilované sondě.
- Debloater opatrně: strážné brány, čtecí cesty a ochranná omezení zůstanou,
  žádné živé odinstalace ani plošné vypínání služeb.
- Dluží uživatel: vizuální potvrzení bliknutí při otevírání/zavírání
  (17.77.0/17.78.0) – na dálko se změřit nedá.

## poučení pro příště

- Sonda musí přepisovat přesnou signaturu exportu:
  `spanky_get_event_log_channels_utf8(buffer, capacity) -> isize` (kladné =
  zapsaných bajtů, záporné = potřebná velikost). Vymyšlený `out int needed`
  vrátil `nativeChannels=0` a vypadalo to jako chyba jádra.
- U mutation se parita dokazuje bez ztráty: sweep jen nad kanály s
  `RecordCount = 0` a čtení počtu záznamů i po sweepu. Odmítnutí bez elevace
  jsou důkaz, ne šum – obě cesty musejí vrátit tutýž Win32 kód.
- Návratový marker `-1` spotřebovává jednu hodnotu celého číselného oboru,
  proto se Win32 kód nad `i32::MAX` musí saturovat na `i32::MAX`, jinak by
  odmítnutí vypadalo jako „já neodpověděl“.
- Sonda nesmí míšet pořadí pasů: projekce maršalovaná v předchozím pasu zlevní
  ten následující. Každý pas potřebuje vlastní čerstvý `Fill()`; pro studený
  číslo spustit produkční cestu jako první (`d82probe 2 prod`).
- `GC.GetTotalAllocatedBytes` je per-thread metrika – v paralelním pasu změří
  jen vlákno volajícího, proto se z ní nedělá žádné tvrzení.
- Buněčný formát exportů je caret escapovaný (`^^ ^I ^J ^M ^Z`), ne backslash;
  sonda musí použít tutýž `DecodeCell` jako production, jinak vymyslí vlastní
  rozdíly.
- Mikrobenchmark v PowerShellu nadhadnotí smyčku o dva řády; rozhodovat musí
  zkompilovaná sonda. Agregátor markerů musí vyloučit `ageMs`.
- A/B sonda musí brát tvary vstupů z výrobní tabulky (počty jmen, počty řádků).
- `build-release.ps1` pouze přes `pwsh` 7; výstup mimo `artifacts/` (maže se),
  verdikt je v `.ai-state/LAST_RELEASE_CHECKPOINT.json`.
- `Start-Process -Verb RunAs -Wait -PassThru` nechává `ExitCode` prázdný –
  instalaci dokazují EXE FileVersion, hash DLL a HKLM `DisplayVersion`.
  `powershell.exe -Command "… $_ …"` z Bashu se rozepíše – data do jednoduchých
  uvozovek, složitější příkazy do `.ps1` s `-File`.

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
přes UAC → EXE/HOST/DLL/HKLM → `get-live-project-state.ps1 -AsJson` →
WORK_PROGRESS ř. 1 na nové Source číslo → record commit → 0 dirty.
