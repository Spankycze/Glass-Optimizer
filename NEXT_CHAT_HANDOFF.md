# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.100.0`, VerifiedRelease `17.99.0`, Installed `17.99.0.0` – tři
  různé skutečnosti, nenavozuj instalovanou verzi ze zdroje.
- Dávka 97 vydána jako 17.99.0: obsahový commit `789ffe9` + scopový `6ea8641`
  (cizí resume soubory), brána `RELEASE_OK total=160,63s` (varování
  `RELEASE_PERFORMANCE_REGRESSION gui-publish` a `payload-stage-compress`,
  `RELEASE_PERF_HISTORY_OK` prošla), CoreTests 116/116, QualityTests 43/43,
  instalátor SHA `D9542AEBCAD7383BD457C5DBF2943E5EAFD2156A9DE528E5B4885C7716E7584B` /
  46,98 MB, EXE `17.99.0.0`, HKLM `17.99.0`, DesktopInstallerCount 1.
- DLL `F33D900620A3C478D6E96BF3A4CAB97D5A2F61CD1D3A5B292BF3D177BFC70F0B` /
  749 056 B (shodné s instalovaným), crate `13.18.0`, Runtime ABI
  `0x000D3A00`, `RuntimePolicyAbi` `0x000D1900`.
- Větve `publish/17.2.0-production`, po zapisování dokumentů doplní se
  record commit.

## Co dávka 97 udělala

- Čtyři searche nad upstream dokumentem (`CreateUdpTcp`/`CreateDoh`/`CreateDot`/
  `CreateDoq`), výchozí porty, HTTPS brána a slučování klíčů jsou
  `dns_upstream.rs` + export `spanky_parse_dns_upstream_utf8`;
  `ParseUpstreamSource` volá nejdřív jádro a jen bez verdiktu staví tabulku sám.
- Měřeno na živém dokumentu (62 188 B, 340 volacích míst): sken 0,344 ms proti
  0,520 ms přes `Regex` = 1,51×, celek přes FFI 0,752 ms ⇒ vydáváme pokrytí,
  ne zrychlení. Proces se tam nikdy nespouštěl.
- Parita 0 rozdílů (oracle = předchozí managed builder, kandidát = produkční
  cesta, třetí sonda tvrdí, že odpovědělo jádro: 213 odpovědí / 4 fallbacky).
  Tři vstupy bez verdiktu záměrně: tab/newline uvnitř uvozovek, prázdný dokument.
- Zjištěno měřením: `Uri.TryCreate` ořízne okraje, bere `\\` jako `/` a prázdný
  port za dvojtečkou = výchozí port schématu; selhání `int.TryParse` nechává
  výchozí port; `OrdinalIgnoreCase` skládá 1:1, Rust `to_lowercase()` může
  prodloužit ⇒ klíč se składa po znacích.
- Disková cesta (`dns-resolvers.json`) zůstává managed: `IsValid`/`Key` sdílí
  JSON čtení a crate `serde_json` nemá. Vzhled ani UI se nezměnily.
- Sonda: `devtools/probe-dns-upstream-native.ps1` (parita + časy, `PARITY_OK`).

## Další krok

1. Dávka 97 S3 / další dávka: tabulka `WindowsDefaultGuardService`
   (8 skupin, 11 pravidel, odvozené `NeedsAdministrator`) – data, ne text.
2. Zákon portu (dávky 92/93/94): textové pravidlo nad stringem, který už
   volající drží, se neportuje – portable je jen to, co odstraní spuštění
   procesu, nebo to, co musí být na hranici fail-closed.
3. Co zbývá z textu: `GTweakLocalScriptService` sken `https?://…` a JSON/admise
   deníky – tam je nutná ruka strict JSON reader, crate `serde_json` nemá.
4. Na rozhodovací/mutační straně: zbývající nástroje jsou produkt nebo
   bezpečnostní brána (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`,
   `whoami /groups`); registry mutace zůstávají na trvanlivém zápisu.
5. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
6. Pokrytí (dotaz „co není v Rustu“): C# 162 790 ř., `MainWindow*.cs` 46 969 =
   vzhled, `Services/` 108 055; Rust 27 237 ř. / 334 unikátních exportů.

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
