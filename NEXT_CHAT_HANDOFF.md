# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.104.0`, VerifiedRelease `17.103.0`, Installed `17.103.0.0` – tři
  různé skutečnosti, neodvozuj instalovanou verzi ze zdroje.
- Dávka 101 vydána jako 17.103.0: obsahový commit `13f2c3a`, brána
  `RELEASE_OK total=131,83s` (`VERSION_BUMP_OK 17.103.0 -> 17.104.0`),
  CoreTests 24 v bráně i celých 116/116 cíleně, QualityTests 43/43, instalátor
  SHA `F8D395B29A15AA311C9FD5514407F5B4C6AF87F84493D786B1363434259B29DD` /
  46,99 MB (DesktopInstallerCount 1). Instalace `--silent-install` přes UAC,
  ověřeno výstupem: EXE `17.103.0.0`, HKLM `17.103.0`, DLL
  `CEFE8019D7A823A6FBCD73A88BA8B898C9AABF6DCC262597866AD3D7CAF87D70` /
  778 240 B – v adresáři instalace shodná s `NATIVE_BUILD_OK` brány.
- Crate `13.22.0`, Runtime ABI `0x000D3E00`, `TextGuardRulesAbi` `0x000D3E00`,
  `RuntimePolicyAbi` `0x000D1900`.
- Větve `publish/17.2.0-production`, po zápisu dokumentů record commit.

## Co dávka 101 udělala

- Šest strážných textových pravidel odpovídá jádro, protože jde o fail-closed
  hranici před rozbalením, zásahem nebo stažením: členové archivu a typy
  položek (`ArchiveSafetyService`), jméno služby pro pozastavení
  (`GTweakPortCatalog`), cesta naplánovaného úkolu (`TaskSchedulerService`),
  oficiální prefix installeru (`AppUpdateService`), 40místý commit
  (`WinUtilServicePolicy`). Nové `entry_guard.rs`, `name_rules.rs`,
  `release_guard.rs` (dohromady 15 testů) a šest exportů; managed pravidla
  zůstala nedotčená jako fallback za `-1`.
- Parita 439 verdiktů nad šesti korporusem, 0 rozdílů: jádro zodpovědělo 403,
  36 odmítnuto, 93 přijato / 346 zamítnuto. Korpus členů archivu obsahuje i
  řádky produkčního `RunArchiveEntrySmoke`. Sonda
  `devtools/probe-guards-native.ps1`.
- Kde zůstává managed a proč: `IsNullOrWhiteSpace`, `IsPathRooted` a
  `Split('.')[0]` nad cestou jsou gramatika .NET runtime (naměřeno:
  `C:relative\x` i `C:` kořenové, `a:bat` ne) – její přepis by portoval
  runtime, ne pravidlo aplikace. Meze 0 a 20 000 řádků a text výjimky
  pojmenovávající segment zůstaly v managed preludu, proto se zamítnutý člen
  projde segmenty ještě jednou a přijatý ne.
- Poučení z měření: `OrdinalIgnoreCase` nesloží žádnou jednotku ≥ U+0080 na
  ASCII znak – ověřeno sweepem 63 360 jednotek BMP proti 95 ASCII jehlám,
  `ascii_fold_would_mislead=0`; proto `entry_guard` nad U+0080 mlčí (kromě
  tří superscriptů, které pravidlo samo jmenuje) a `release_guard` odpoví
  `false` bez tabulky. Mimo BMP rozhoduje délka. Null pointer `-1`, vnitřní
  nula facade odmítne 6/6, čtecí strop 1 048 575 platí přesně na hranici.
- Není to zrychlení: verdikt 0,01–0,30 µs managed proti 0,11–0,47 µs primému
  exportu, poměr 0,09×–1,60×; produkční cesta sondou nese i reflexní dispatch.
- Korekce plánování: handoff předchozí relace uváděl cíl „`GTweakLocalScriptService`
  sken `https?://…` a JSON“ – soubor nic takového neobsahuje; regex žije v
  `GTweakToolsetService` nad staženým HTML, což je HTTP produktová cesta.
  Než dávku naskopíš, inventurou ověř, že soubor to pravidlo skutečně má.
- Dávka 100 (17.102.0, `8e1f680`): klasifikační seznamy v jádře, 583 verdiktů,
  0 rozdílů. Vzhled ani UI se nezměnily.

## Další krok

1. Dávka 102: inventura zbylých managed bezpečnostních pravidel nad textem,
   který už volající drží (`SanitizeFileName`, `LooksLikeDirectDownload`,
   ověřování argumentů privilegovaného spouštěče) – portuj jen ty, které musí
   být fail-closed; u každého nejdřív změř, že na to soubor opravdu má.
2. Zákon portu (dávky 92/93/94/98-101): textové pravidlo nad stringem, který
   už volající drží, se neportuje pro čas – portable je to, co odstraní
   spuštění procesu, nebo to, co musí být na hranici fail-closed.
3. Na rozhodovací/mutační straně: zbývající nástroje jsou produkt nebo
   bezpečnostní brána (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`,
   `whoami /groups`); registry mutace zůstávají na trvanlivém zápisu.
4. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
5. Pokrytí (dotaz „co není v Rustu“, přeříkáno po davce 101): C# 163 067 ř.,
   `MainWindow*.cs` 46 969 = vzhled, `Services/` 108 332; Rust 29 718 ř. a 368
   `#[no_mangle]` exportů (362 + 6 nových, žádné duplikované jméno).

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
