# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.110.0`, VerifiedRelease `17.109.0`, Installed `17.109.0.0` – tři
  různé skutečnosti, neodvozuj instalovanou verzi ze zdroje.
- Dávka 107 je hotová, změřená, vydaná a nainstalovaná.
- Vydání 17.109.0: obsahové commity `824ff45` + `0f50156`, brána
  `RELEASE_OK total=127,78s` (`17.109.0 -> 17.110.0`), CoreTests 116/116
  (24 v bráně + 92 cíleně), QualityTests 43/43, instalátor SHA
  `9653F882138C148DEF4AEEC707D5E1D465A5D0CEA5FE8B6D3603A6C2BCAAE3A2` (47,00 MB).
  Instalace `--silent-install` přes UAC doběhla bez chyby; EXE i RuntimeHost
  `17.109.0.0`, HKLM `SpankyhoOptimizer` `17.109.0`, DLL
  `29017952…20E6A0A` / 812 032 B.
- Crate `13.27.0`, Runtime ABI `0x000D4300` (s nímž přišlo i minimum
  `BcdStoreAbi`), `PowerGuardGatesAbi` `0x000D4200`, `SafetyTiersAbi`
  `0x000D4000`, `ProtectedNamesAbi` `0x000D3F00`, `RuntimePolicyAbi`
  `0x000D1900`. Současná DLL `29017952ADC77D6B9C0C8A88CEBEB3CC104EA429E232BE678DEDFA06720E6A0A`
  / 812 032 B.
- Větve `publish/17.2.0-production`, po zápisu dokumentů record commit.

## Co dávka 107 udělala

- `bcdedit /enum {current}` byl jediné zbývající primární čtení přes proces.
  Nový export `spanky_get_bcd_current_rows_utf8` (`bcd_store.rs`) čte hive
  elevovaného procesu přímo: `{current}` je prvek `Elements\24000001`
  jediného objektu typu `0x10100002` (boot manager), cílový objekt pak
  `Objects\{guid}\Elements\<8 hex>` s jedinou hodnotou `Element`. Odpoví
  `název<TAB>podoba\n` pro 11 jmen, o která se aplikace ptá.
- Vyloučeno záměrně a zdůvodněně: úplný text nástroje by vyžadoval enumerci
  svazků a `IOCTL_STORAGE_GET_DEVICE_NUMBER` pro `partition=C:`, dosazení
  aliasů a rozlišení jména podle typu objektu (`21000001` = `osdevice` proti
  `filedevice`). Místo toho každá mezera znamená `-1` = žádný verdikt, takže
  nástroj zůstává fallback a žádná brána nemůže usoudit absenci z neúspěchu.
- Parita `devtools/probe-bcd-store-native.ps1` (elevovaně): 9 párů jmeno→hodnota,
  0 rozdílů, 0 řádků navíc, 1,22 ms versus 50,6 ms = 41,4×. Šest unit testů
  drží tabulku, pravidlo `třída = (id >> 24) & 0x0F` a formátování payloadů.
- Zapojeno na jednom místě: `BcdEditStateService.LoadAsync` je native-first,
  cache/TTL/single-flight/`Invalidate()` a obě BCD smoky se nezměnily;
  read-back po `/deletevalue` v `SystemRepairDiagnosticsService` už nespustí
  druhý proces. `CatalogService` se nedotýká – čte přes službu.

## Další krok

1. Dávka 107: uzavřeno. Read strana inventury 143 míst `ProcessRunner.Run*`
   (29 native-first, 9 pojmenované fallbacky, 54 mutací nástrojem, 50 produkt
   nebo harness, 1 runner) tím nemá žádný zbývající primární read přes proces;
   `fsutil 8dot3name query C:` zůstává zamítnuto měřením (elevovaný proces
   otevře `MountedDevices`, ale per-volume nastavení v registru není).
   Dále vyloučeno měřením: `ParseEightDotThreeVerdict`, `ModuleVersion`
   z `.psd1` (93), `netsh int tcp show global` (text je produkt),
   `…/Create /TR /SC ONLOGON` (jiný tvar definice), `oh-my-posh version`
   (liší se od file verze).
2. Zákon portu (dávky 92/93/94/98-106): textové pravidlo nad stringem, který
   už volající drží, se neportuje pro čas – portable je to, co odstraní
   spuštění procesu, nebo to, co musí být na hranici fail-closed.
3. Na mutační straně: zbývající nástroje jsou produkt nebo bezpečnostní brána
   (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`, `whoami /groups`);
   registry mutace zůstávají na trvanlivém zápisu.
4. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
5. Pokrytí (dotaz „co není v Rustu", přepočteno po davce 107): C# 163 544 ř.,
   `MainWindow*.cs` 46 969 = vzhled, `Services/` 108 809; Rust 33 040 ř.
   v 53 souborech a 383 `#[no_mangle]` exportů (382 z davky 106 + 1 nový,
   všech 383 jmen jedinečných).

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
- `DllImport` na task/scheduler exporty musí mít `CharSet = CharSet.Unicode`
  (jako `RustNativeCore`); bez něj se řetězec marshaluje ANSI, jádro čte smeti
  a vrátí `-1` pro každé jméno – vypadá to jako selhání jádra, ne sondy.
- `cargo fmt` přes celý crate zanechá formátovací šum v otherwise nedotčených
  souborech – vracet na HEAD blob (`git cat-file blob HEAD:<path>`), a po
  jakékoli EOL úpravě kontrolovat `git diff --numstat` (lib.rs byl CRLF).
- Trvalá poučení této relace jdi do project auto-memory (index má strop
  25 000 B na vložení; zápis binárně bezpečně přes Edit, nikdy `open('wb')`
  před sestavenim payloadu). Sdílenou Obsidian poznámku nepřepisovat.
