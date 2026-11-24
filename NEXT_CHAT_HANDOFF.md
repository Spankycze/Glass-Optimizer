# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.106.0`, VerifiedRelease `17.105.0`, Installed `17.105.0.0` – tři
  různé skutečnosti, neodvozuj instalovanou verzi ze zdroje.
- Dávka 103 vydána jako 17.105.0: obsahový commit `c6120cd`, brána
  `RELEASE_OK total=128,54s` (`VERSION_BUMP_OK 17.105.0 -> 17.106.0`),
  CoreTests 116/116 (24 v bráně + 92 cíleně), QualityTests 43/43, instalátor
  SHA `97F3548AEA85298D60D1D2B1E2C9BB80D9D97BBDF55DEBEA074497427124FFD8`
  (46,99 MB, DesktopInstallerCount 1). Instalace `--silent-install` přes UAC,
  ověřeno z živého systému: EXE i RuntimeHost `17.105.0.0`, HKLM `17.105.0`,
  DLL `844E1BB83EA40D29992F8D4C8DA2C2F9DD43E716E9DDFC5F7472A088CD199D9D` /
  785 920 B – shodná s `NATIVE_BUILD_OK` i s working tree.
- Crate `13.24.0`, Runtime ABI `0x000D4000`, `SafetyTiersAbi` `0x000D4000`,
  `ProtectedNamesAbi` `0x000D3F00`, `RuntimePolicyAbi` `0x000D1900`.
- Větve `publish/17.2.0-production`, po zápisu dokumentů record commit.

## Co dávka 103 udělala

- Tři tabulky tierů, nad kterými rozhoduje zásah, odpovídá jádro, protože omyl
  ve svolující straně vypne servicing úlohu, zastaví kritickou službu nebo
  pustí automatický engine do teritoria člověka: předpony cest úloh
  (`TaskSafetyService`, 7 + 7), jména služeb (`ServiceSafetyService`, 25 + 20)
  včetně přípony instance jednoho uživatele (`CDPUserSvc_f4a2`, pravidlo
  `NormalizeServiceName` s `Uri.IsHexDigit`) a sekce/skupina/identifikátor
  automatického ladění (`AiAutomaticMutationGuard`). Nový `safety_tiers.rs`
  (9 testů) a čtyři exporty; odpověď je číslo shodné s `TaskSafetyLevel` /
  `ServiceSafetyLevel`, `-1` zůstává „žádný verdikt" a managed řetězce jsou
  nedotčený fallback. Sonda `devtools/probe-safety-tiers-native.ps1`.
- Parita 540 verdiktů, 0 rozdílů: 159 cest (67/65/27), 172 jmen služeb
  (78/69/25), 94 dvojic sekce × skupina (62/32), 15 identifikátorů (3/12);
  498 vzalo jádro, 7 padlo na čtecí strop. Diff tabulek: 65/65 položek
  přijato, z 3 476 jednonáhradkových mutací ani jedna.
- Posun proti dávkám 101 a 102: jádro nad U+007F **odpovídá** místo aby
  odmítalo, a to jen proto, že to bylo změřeno – sweep 65 408 BMP jednotek
  proti 26 ASCII jehlám vlastních tabulek dal `ascii_fold_would_mislead=0`.
  Jediná jednotka s ASCII invariantním velkým písmenem je dlouhé s
  (`017F->S`); `fold_unit` z Rustu skládá i tečkované i, .NET ne. Proto se
  porovnává jen okénko, které je celé ASCII. **Korekce davky 102**, která
  tvrdila obojí.
- Dvě pravidla, která se musí při dalším portu opakovat: (1) tabulkové
  membership nad ASCII smí odpovídat i mimo ASCII jen po sweepu
  `ascii_fold_would_mislead=0` nad jehlami **těch vlastních** tabulek;
  (2) sonda musí jádro dotázat týmž textem, jakým se ptá produkce (ne surovým
  vstupem) – jinak vyrábí fantómové rozdíly.
- Zůstalo managed s důvodem: české důvody tieru, brána `build >= 26100` a
  rozbalení `TweakDefinition` nejsou textová pravidla. `SanitizeFileName`
  (`Path.GetInvalidFileNameChars()`) a `LooksLikeDirectDownload` (`Uri`)
  byly uzavřeny **bez portu** jako gramatika runtime – starý handoff je
  mylně uváděl jako kandidáty.
- Není to zrychlení: 0,83 µs managed proti 1,84 µs jádrem na dotaz (20 vstupů
  × 200), jádro je pomalejší; přínos je pokrytí a jediná fail-closed hranice.

## Další krok

1. Dávka 104: ověřování argumentů privilegovaného spouštěče – proměř, které
   z nich jsou tabulka/regular-expression nad textem, který volající drží, a
   které jsou jen gramatika `Path`/`Uri`; u každého nejdřív změř, že soubor
   to pravidlo opravdu má.
2. Zákon portu (dávky 92/93/94/98-103): textové pravidlo nad stringem, který
   už volající drží, se neportuje pro čas – portable je to, co odstraní
   spuštění procesu, nebo to, co musí být na hranici fail-closed.
3. Na rozhodovací/mutační straně: zbývající nástroje jsou produkt nebo
   bezpečnostní brána (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`,
   `whoami /groups`); registry mutace zůstávají na trvanlivém zápisu.
4. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
5. Pokrytí (dotaz „co není v Rustu“, přeříkáno po davce 103): C# 163 273 ř.,
   `MainWindow*.cs` 46 976 = vzhled, `Services/` 108 531; Rust 30 570 ř.
   v 50 souborech a 375 `#[no_mangle]` exportů (371 + 4 nové, všech 375 jmen
   jedinečných).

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
  source nefunguje, piš `\\u00B9`. Bez `-ReferencedAssemblies` najde Add-Type
  `List<>` samo, s `-ReferencedAssemblies @('System.Runtime', …)` ne.
- Projektová auto-memory adresář je v této relaci zakázaný – trvalá poučení
  jdi do Obsidian poznámky (nejprve číst, slučit, nepřepisovat cizí řádky).
