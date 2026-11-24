# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.105.0`, VerifiedRelease `17.104.0`, Installed `17.104.0.0` – tři
  různé skutečnosti, neodvozuj instalovanou verzi ze zdroje.
- Dávka 102 vydána jako 17.104.0: obsahový commit `a6b6910`, brána
  `RELEASE_OK total=128,54s` (`VERSION_BUMP_OK 17.104.0 -> 17.105.0`),
  CoreTests 24 v bráně i celých 116/116 cíleně, QualityTests 43/43, instalátor
  SHA `B913197E108AA8130DB5410872F3AD323EF62792B7F25776EA6E94DA25B24A4A`
  (DesktopInstallerCount 1). Instalace `--silent-install` přes UAC, ověřeno
  výstupem: EXE `17.104.0.0`, HKLM `17.104.0`, DLL
  `762CEE2C5312E9EDA3F28EB1F27B3032E2DEC4318E3F674F75F7B71C2EF1EFEE` /
  779 264 B – shodná s `NATIVE_BUILD_OK` brány.
- Crate `13.23.0`, Runtime ABI `0x000D3F00`, `ProtectedNamesAbi` `0x000D3F00`,
  `RuntimePolicyAbi` `0x000D1900`.
- Větve `publish/17.2.0-production`, po zápisu dokumentů record commit.

## Co dávka 102 udělala

- Tři tabulky jmen, nad kterými rozhoduje mazání, odpovídá jádro, protože
  omyl ve svolující straně smaže data: chráněné cache adresáře
  (`SafeTempCleanupService`, 9 jmen), komponenty odebrané buildem 26100
  (`WindowsComponentCatalogPolicy`, 5 jmen) a kořeny, které si startup cleanup
  smí vzít na sebe (`DataRootCleanupService`, 2 jména). Nový
  `protected_names.rs` (6 testů) a tři exporty; managed tabulky zůstávají
  nedotčené jako fallback za `-1`. Sonda
  `devtools/probe-protected-names-native.ps1`.
- Parita 396 verdiktů, 0 rozdílů: 207 v pěti trecích korpusů (167 odpovědí
  jádra, 40 bez verdiktu), 183 v diffu tabulek proti produkci (16/16 členů
  přijato, z 167 mutací ani jedna) a 6 případů nad skutečnými adresáři, kde
  řídí vyňatí jména z cesty.
- Dvě pravidla, která se musí při dalším portu opakovat: (1) `fold_unit`
  skládá ſ→S a ı→I, kdežto managed `OrdinalIgnoreCase` nesloží žádnou jednotku
  ≥ U+0080 na ASCII znak – proto tabulková membership nad ASCII mlčí, a sweep
  65 408 jednotek BMP proti 40 jehlám, které tabulky opravdu obsahují, musí
  dokázat `ascii_fold_would_mislead=0`, jinak je brána chybná. (2) Sonda musí
  jádro dotázat týmž textem, jakým se ptá produkce (ne surovým vstupem) – jinak
  vyrábí fantómové rozdíly.
- Zůstalo managed s důvodem: vyňatí jména z cesty, `build >= 26100` a existence
  / reparse / prázdnost adresáře jsou gramatika cest a dohled nad souborovým
  systémem, ne textové pravidlo.
- Není to zrychlení: 0,01–0,02 µs managed proti 0,79–1,56 µs primému exportu;
  produkční číslo sondy nese reflexní dispatch a nepublikuje se.
- Poučení z relace: před pokračováním ověř na disku a v `git log`, co skutečně
  existuje – poznámka před kompakcí tvrdila soubor i vydání, které neběhly.
- Dávka 101 (17.103.0, `13f2c3a`): šest strážných textových pravidel, 439
  verdiktů, 0 rozdílů; `IsNullOrWhiteSpace`/`IsPathRooted`/`Split('.')[0]`
  zůstávají gramatika .NET runtime.

## Další krok

1. Dávka 103: inventura zbylých managed bezpečnostních pravidel nad textem,
   který už volající drží (`SanitizeFileName`, `LooksLikeDirectDownload`,
   ověřování argumentů privilegovaného spouštěče) – portuj jen ty, které musí
   být fail-closed, a nejdřív měř, že soubor to pravidlo opravdu má.
2. Zákon portu (dávky 92/93/94/98-102): textové pravidlo nad stringem, který
   už volající drží, se neportuje pro čas – portable je to, co odstraní
   spuštění procesu, nebo to, co musí být na hranici fail-closed.
3. Na rozhodovací/mutační straně: zbývající nástroje jsou produkt nebo
   bezpečnostní brána (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`,
   `whoami /groups`); registry mutace zůstávají na trvanlivém zápisu.
4. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
5. Pokrytí (dotaz „co není v Rustu“, přeříkáno po davce 102): C# 163 114 ř.,
   `MainWindow*.cs` 46 969 = vzhled, `Services/` 108 379; Rust 30 038 ř. a 371
   `#[no_mangle]` exportů (368 + 3 nové, žádné duplikované jméno).

Cyklus: změna → cílená sonda na `src/.../Native/Spanky.NativeCore.dll` pod
`pwsh` 7 → blok CHANGELOG **před** bránou → scopový commit →
`build-release.ps1` pod `pwsh` 7 → `--silent-install` přes UAC → EXE/DLL/HKLM →
`get-live-project-state.ps1 -AsJson` → řádek 1 WORK_PROGRESS na nové Source
číslo → QualityTests 43/43 → record commit.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` – v
  `PerformanceProfilesService` (apply, read-back, popis UI) **i** čtyři
  `call :ensure` v `PowerPlanGuardService.BuildGuardScript`. Živý power plán
  bez přímého pokynu nedlábit.
- XAML a veškerý `MainWindow*` code-behind = vzhled, sahá se pod něj.
- Testy: CoreTools/CoreTests fixní 9-source allowlist, 116 testů
  (24 + 92), QualityTests 43; žádné nové soubory ani teorie, starých
  3 372 nespouštět.
- Žádná nová diagnostická UI ani metriky do aplikace; žádné živé změny NIC,
  DNS, registry, driverů a služeb; RAM cleanup nepatří do tohoto Optimizeru.
- Bez destructivního checkout/reset/stash; cizí dirty práci zachovat scopovým
  commitem. Brána maže `artifacts/` → log mimo; `| tail` klame exit kódem.
- `SourceArchitectureTests` váže řádek 1 WORK_PROGRESS na `SpankyVersion` po
  bumpu, blok CHANGELOG před bránou ( jinak exit 73) a existenci
  `--repair-worker-ipc-smoke`.
- Sonda pod `Add-Type`: `DllImport` cíl musí být double-quoted C# literál
  (single quotes = CS1012), escape cesty `\\`; Rust-style zápis `\\u{00B9}` v C#
  source nefunguje, piš `\\u00B9`.
- Projektová auto-memory adresář je v této relaci zakázaný – trvalá poučení
  jdi do Obsidian poznámky (nejprve číst, slučit, nepřepisovat cizí řádky).
