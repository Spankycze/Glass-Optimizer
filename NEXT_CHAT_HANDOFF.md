# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.109.0`, VerifiedRelease `17.108.0`, Installed `17.108.0.0` – tři
  různé skutečnosti, neodvozuj instalovanou verzi ze zdroje.
- Dávka 106 vydána jako 17.108.0: obsahový commit `f19ac69`, brána
  `RELEASE_OK total=135,94s` (`VERSION_BUMP_OK 17.108.0 -> 17.109.0`),
  CoreTests 116/116 (24 v bráně + 92 cíleně), QualityTests 43/43, instalátor
  SHA `8860C1D0A0B919F15CF7E9E943E4BFFE121D14BC46769128A762EE5970F71F65`
  (47,00 MB). Instalace `--silent-install` přes UAC, exit 0, ověřeno z živého
  systému: EXE `17.108.0.0`, HKLM `SpankyhoOptimizer` `17.108.0`, DLL
  `7A3BEDE4E7897520DB83556607737E48222A0016F5C24A39E4E0E14B4A11042E` /
  802 816 B – shodná s `NATIVE_BUILD_OK`, working tree i instalací.
  Živý `hardware.log` po instalaci: 0 chyb, 0 „requires task verification".
- Crate `13.26.0`, Runtime ABI `0x000D4200`, `PowerGuardGatesAbi` `0x000D4200`,
  `SafetyTiersAbi` `0x000D4000`, `ProtectedNamesAbi` `0x000D3F00`,
  `RuntimePolicyAbi` `0x000D1900`.
- Větve `publish/17.2.0-production`, po zápisu dokumentů record commit.

## Co dávka 106 udělala

- Obě brány „je most registrován?" se ptaly `schtasks /Query /TN <název>
  /FO LIST`; nově `spanky_get_task_state` přes `TryVerifyTaskRegistration`,
  bez procesu, predikáty i texty logů na fallbacku beze změny.
- Opraven verdikt, který nikdy nevznikl: jádro srovnávalo `0x80070490`,
  scheduler ale odpovídá `0x80070002` (úlohy = XML soubory) a `GetFolder`
  totéž; `tasks::is_absence` teď pokrývá i `0x80041325`, `delete` skládá
  „už odstraněno" do `0`. Odepřený přístup zůstává `-1`.
- Parita `PROBE_TASK_LIFECYCLE_OK`: 37 jmen, 0 rozdílů (23× registrováno,
  8× absence, 3× bez verdiktu); 24,75 ms versus 0,50 ms.
- Nástrojové s důvodem: `/Create` (RegisterTask odmítá SYSTEM subjekt psaný
  ne-SYSTEM procesem, `0x80041318`), `/End` a `/Run` (paritu by dal jen
  stop/start živé SYSTEM úlohy).

## Další krok

1. Dávka 107: inventura 143 míst `ProcessRunner.Run*` proměřena mechanicky +
   ručně (29 native-first, 9 pojmenované fallbacky, 54 mutací nástrojem,
   50 produkt nebo harness, 1 runner). Read strana tím uzavřena – jediná
   zbývající primární čtení přes proces jsou `bcdedit /enum {current}`
   (`BcdEditStateService.cs:112`, `SystemRepairDiagnosticsService.cs:591`) a
   `fsutil 8dot3name query C:` (změřeno: elevovaný proces otevře
   `MountedDevices`, ale pod `\DosDevices\C:` žádná per-volume nastavení
   nejsou; 12 ms teplo versus 344 ms studeno).
   `bcdedit` probe: app má `requireAdministrator`, hive `HKLM\BCD00000000` se
   elevovaně otevírá (`Description` hodnoty, `Objects\{guid}\Description\Type`),
   neelevovaně ACCESS_DENIED – `bcdedit /enum` je tím jediné, co funguje i bez
   elevace. `Objects\{guid}\Elements` přes `OpenSubKey` vyjmenovat nešlo, takže
   přístup k hodnotám není dokázán: další krok je ověřit syrový
   `RegOpenKeyExW(KEY_READ)` z Rustu, ne spekulovat. Vyloučeno měřením dále:
   `ParseEightDotThreeVerdict`, `ModuleVersion` z `.psd1` (93),
   `netsh int tcp show global` (text je produkt), `…/Create /TR /SC ONLOGON`
   (jiný tvar definice), `oh-my-posh version` (liší se od file verze).
2. Zákon portu (dávky 92/93/94/98-106): textové pravidlo nad stringem, který
   už volající drží, se neportuje pro čas – portable je to, co odstraní
   spuštění procesu, nebo to, co musí být na hranici fail-closed.
3. Na mutační straně: zbývající nástroje jsou produkt nebo bezpečnostní brána
   (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`, `whoami /groups`);
   registry mutace zůstávají na trvanlivém zápisu.
4. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
5. Pokrytí (dotaz „co není v Rustu", přepočteno po davce 106): C# 169 415 ř.,
   `MainWindow*.cs` 46 969 = vzhled, `Services/` 108 750; Rust 32 381 ř.
   v 52 souborech a 382 `#[no_mangle]` exportů (všech 382 jmen jedinečných,
   bez nového exportu - dávka 106 opravovala verdikt už vydaného).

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
