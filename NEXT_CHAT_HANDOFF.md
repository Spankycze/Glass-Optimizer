# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.108.0`, VerifiedRelease `17.107.0`, Installed `17.107.0.0` – tři
  různé skutečnosti, neodvozuj instalovanou verzi ze zdroje.
- Dávka 105 vydána jako 17.107.0: obsahový commit `f26cc6c`, brána
  `RELEASE_OK total=135,75s` (`VERSION_BUMP_OK 17.107.0 -> 17.108.0`),
  CoreTests 116/116 (24 v bráně + 92 cíleně), QualityTests 43/43, instalátor
  SHA `EAECD95526D121093F61D9E9DFD1939C0176A94CC07905947FA92F05F43DEE7B`
  (47,00 MB, DesktopInstallerCount 1). Instalace `--silent-install` přes UAC,
  ověřeno z živého systému: EXE `17.107.0.0`, HKLM `17.107.0`, DLL
  `B55750CE9B7C7655457DFEE7AF749F47971CF360BB8E5083497F76DB10313F2F` /
  802 816 B – shodná s `NATIVE_BUILD_OK` i s working tree.
- Crate `13.26.0`, Runtime ABI `0x000D4200`, `PowerGuardGatesAbi` `0x000D4200`,
  `SafetyTiersAbi` `0x000D4000`, `ProtectedNamesAbi` `0x000D3F00`,
  `RuntimePolicyAbi` `0x000D1900`.
- Větve `publish/17.2.0-production`, po zápisu dokumentů record commit.

## Co dávka 105 udělala

- Tři rozhodnutí stráže power plánu odpovídá jádro, protože každé z nich je
  brána: komu z naplanovaných úloh patří akce `Exec` (teprve tato odpověď
  dovoluje cizí úlohu nahradit nebo smazat – `name_rules` nesmí rozhodovat
  dvakrát), který řádek vlastního stavového logu dokládá dokončený běh
  (půlka záznamu nesmí číst jako úspěch) a zda hodnota BCD, jejímž smazáním
  byl nástroj pověřen, v read-backu `bcdedit /enum {current}` pořád je
  (omyl hlásí dokončenou opravu, která nechala override platform clock).
- Exporty `spanky_guard_exec_owned_guid_utf16` (verdikt + GUID do 37 jednotek
  UTF-16), `spanky_guard_status_line_is_successful`,
  `spanky_bcd_setting_line_present`; verdikt 1/0/-1, `-1` = „žádný verdikt" a
  volající si ponechává managed pravidlo byte za bytem.
- Parita 327 838 verdiktů, 0 rozdílů (`devtools/probe-power-guard-native.ps1`,
  `PROBE_POWER_GUARD_OK`): E1 36 + E1-SWEEP 131 070 + E1-XML 7 + E2 36 +
  E2-SWEEP 65 535 + E3 84 + E3-SWEEP 131 070. Export odmítl 2 (cesta skriptu
  mimo ASCII), wrapper 3 (NUL), 1 vstup s NUL zůstal na managed pravidle.
- Zůstává managed s důvodem: rozbor XML dokumentu úlohy (zakázané DTD a
  velikostní strop má managed čtečka), okno 16 KB nad stavovým souborem,
  `SequenceEqual` nad skriptem a text `BuildGuardScript` /
  `BuildCreateArguments` – produkt, ne verdikt.
- Není to zrychlení: 2000 volání trvalo oracle 1 ms, export 4 ms, wrapper 2 ms;
  přínos je jediná fail-closed hranice.

## Další krok

1. Dávka 106: na rozhodovací straně zbývá proměřit, které z dotazů, které
   dnes váží spuštění nástroje, jdou zavřít bez procesu (inventura
   `ProcessRunner` z davky 85), a které jsou mutace nástrojem – ty zůstávají.
2. Zákon portu (dávky 92/93/94/98-105): textové pravidlo nad stringem, který
   už volající drží, se neportuje pro čas – portable je to, co odstraní
   spuštění procesu, nebo to, co musí být na hranici fail-closed.
3. Na rozhodovací/mutační straně: zbývající nástroje jsou produkt nebo
   bezpečnostní brána (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`,
   `whoami /groups`); registry mutace zůstávají na trvanlivém zápisu.
4. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
5. Pokrytí (dotaz „co není v Rustu", přeříkáno po davce 105): C# 163 469 ř.,
   `MainWindow*.cs` 46 969 = vzhled, `Services/` 108 734; Rust 32 348 ř.
   v 52 souborech a 382 `#[no_mangle]` exportů (379 + 3 nové, všech 382 jmen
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
- Měřená tabulka bílych znaků: regulární výraz `\s` v .NET je
  `[\f\n\r\t\v\x85\p{Z}]`, tedy TYŽ množina jako `char.IsWhiteSpace` –
  U+2028 i U+2029 do ní patří. Dvojí tabulka v jádře byla omylem.
- Sonda `Add-Type` uvnitř single-quoted here-stringu: inicializátor `List<>`
  uzavírej `};` (špatně `];` se projeví až CS1001 o dvacet řádků dál);
  `DllImport` cíl musí být double-quoted C# literál (single quotes = CS1012),
  escape cesty `\\`; Rust-style `\\u{00B9}` v C# nefunguje, piš `\\u00B9`.
- `cargo fmt` přes celý crate zanechá formátovací šum v otherwise nedotčených
  souborech – vracet na HEAD blob (`git cat-file blob HEAD:<path>`), a po
  jakékoli EOL úpravě kontrolovat `git diff --numstat` (lib.rs byl CRLF).
- Projektová auto-memory adresář je v této relaci zakázaný – trvalá poučení
  jdi do Obsidian poznámky (nejprve číst, slučit, nepřepisovat cizí řádky).
