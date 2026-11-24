# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.101.0`, VerifiedRelease `17.100.0`, Installed `17.100.0.0` – tři
  různé skutečnosti, nenavozuj instalovanou verzi ze zdroje.
- Dávka 98 vydána jako 17.100.0: obsahový commit `a2a57f7`, brána
  `RELEASE_OK total=139,99s` (jediné ne-fat varování
  `smoke-software-updater 11 759 ms / limit 9 416 ms`), CoreTests 116/116,
  QualityTests 43/43, instalátor SHA
  `943A745C7DD4290F9AC479B433014C51F09FA763018752B20EABABC44D7DB804` /
  49 259 478 B, `INSTALLER_EXIT 0`, EXE `17.100.0.0`
  (product `17.100.0+a2a57f7`), HKLM `17.100.0`, DesktopInstallerCount 1.
  V install adresáři nejsou `RuntimeHosts` (adresáře jen `Assets`, `cs-CZ`,
  `en-us`, `Microsoft.UI.Xaml`, `Resources`), verze se proto ověřuje z EXE.
- DLL `FFF8D7FF1ADABF4A26DDD5E77FB3510ECB0551CD0B1C6FBC3329E47E14E8F7AA` /
  760 320 B (shodné s instalovaným), crate `13.19.0`, Runtime ABI
  `0x000D3B00`, `RuntimePolicyAbi` `0x000D1900`.
- Větve `publish/17.2.0-production`, po zapisování dokumentů doplní se
  record commit.

## Co dávka 98 udělala

- `PrivilegedProcessRunner` (brána toho, co smí aplikace spustit zvýšenými
  právy) se rozhoduje v jádře: `privileged_gate.rs` (731 ř., 10 testů) a
  exporty `spanky_privileged_executable_allowed`,
  `spanky_privileged_arguments_allowed`. Managed pravidla zůstala beze změny
  jako fallback za `-1`.
- Parita 86/86, 0 rozdílů (43 povoleno / 43 zamítnuto) nad vstupy ze 23 reálných
  volacích míst; sonda počítá i vlastní FFI dotazy (85 odpovědí / 1 odmítnutí),
  takže nemohla projít na fallbacku. `devtools/probe-privileged-gate-native.ps1`.
- Není to zrychlení: 0,110 ms proti 0,071 ms na řádek = 0,64×, ~0,5 µs navíc
  před launchem procesu. Portujeme pro fail-closed hranici, tvrdíme pokrytí.
- Z kontroly chování (ne odhad): `switch` po `Path.GetFileName().ToLowerInvariant()`
  srovnává ordinálně ⇒ jádro nesmí skládat podruhé; `int.TryParse` na U+00A0 a
  číslici selhává; regex `$` dovoluje koncový LF; `Trim()` ořízně přesně tabulku
  25 WHITESPACE jednotek.
- Nález mimo port: argument resetu DHCP (`netsh dnsclient set dnsserver … index=`)
  stávající schválená smlouva zamítá – chování se neměnilo, čeká na rozhodnutí.
- Vzhled ani UI se nezměnily.

## Další krok

1. Dávka 99: tabulka `WindowsDefaultGuardService`
   (8 skupin, 11 pravidel, odvozené `NeedsAdministrator`) – data, ne text.
2. Zákon portu (dávky 92/93/94/98): textové pravidlo nad stringem, který už
   volající drží, se neportuje pro čas – portable je to, co odstraní spuštění
   procesu, nebo to, co musí být na hranici fail-closed.
3. Co zbývá z textu: `GTweakLocalScriptService` sken `https?://…` a JSON/admise
   deníky – tam je nutná ruka strict JSON reader, crate `serde_json` nemá.
4. Na rozhodovací/mutační straně: zbývající nástroje jsou produkt nebo
   bezpečnostní brána (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`,
   `whoami /groups`); registry mutace zůstávají na trvanlivém zápisu.
5. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
6. Pokrytí (dotaz „co není v Rustu“): C# 162 838 ř., `MainWindow*.cs` 46 969 =
   vzhled, `Services/` 108 103; Rust 28 003 ř. / 355 unikátních exportů.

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
- Projektová auto-memory adresář je v této relaci zakázaný – trvalá poučení
  jdi do Obsidian poznámky (nejprve číst, slučit, nepřepisovat cizí řádky).
