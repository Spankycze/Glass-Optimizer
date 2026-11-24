# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.102.0`, VerifiedRelease `17.101.0`, Installed `17.101.0.0` – tři
  různé skutečnosti, neodvozuj instalovanou verzi ze zdroje.
- Dávka 99 vydána jako 17.101.0: obsahový commit `5feb0a7`, brána
  `RELEASE_OK total=133,12s` (bez varování, `RELEASE_HOST_PUBLISH_MS 831`),
  CoreTests 116/116, QualityTests 43/43, instalátor SHA
  `F8D72F5508D67E5D332FB8FD98907DB06D766072748B71BFC8285D19E8C38D14` /
  49 267 670 B, `INSTALLER_EXIT 0`, EXE `17.101.0.0`
  (product `17.101.0+5feb0a7`), HKLM `17.101.0`, DesktopInstallerCount 1.
  V install adresáři nejsou `RuntimeHosts` (adresáře jen `Assets`, `cs-CZ`,
  `en-us`, `Microsoft.UI.Xaml`, `Resources`), verze se proto ověřuje z EXE.
- DLL `B4225CF299E1F69D747A2A642CC670736B5CBFA906A6EC55602F2717777B6C51` /
  767 488 B – strict rebuild brány ji reprodukoval přesně (`NATIVE_BUILD_OK`),
  Crate `13.20.0`, Runtime ABI `0x000D3C00`, `RuntimePolicyAbi` `0x000D1900`.
- Větve `publish/17.2.0-production`, po zápisu dokumentů record commit.

## Co dávka 99 udělala

- `WindowsDefaultGuardService` je jediné místo, které řekne, že hodnota
  registru je odchylka od výchozího stavu Windows; verdikt pouští smazání či
  přepis pod HKLM a vymezuje, které skupiny smí worker vzít s právy správce.
  Tabulka 11 pravidel a 8 skupin nyní žije v `default_guard.rs` (12 testů) a
  managed zůstává beze změny jako fallback za `-1`.
- Parita nad maticí, ne nad vzorkem: 4 356 verdiktů (11 × 9 druhů × 44 tvarů
  hodnoty) s 0 rozdíly, 346 vrátit / 3 978 nechat / 32 výjimek, které
  vyhodila i stará cesta; 88 buněk druhu, 11 dotazů na mazání, 13 dotazů na
  skupinu. Sonda srovnává i svou kopii tabulky z produkční pole po poli.
  `devtools/probe-default-guard-table-native.ps1`.
- Zjištění, které sonda vynutilo: přes hranici leze vykreslený text a číslo
  druhu, nikdy CLR typ. Text `-1` pod druhem DWORD by v jádře vypadal jako
  celočíselná `-1`, na niž se `SvcHostSplitThresholdInKB` vrací. Produkční
  předměstí proto pouští jen dvojice, které registru skutečně vyrobí, a osm
  hazardních dvojic odpovídá jako před portem.
- Není to zrychlení: 0,102 µs managed proti 0,104 µs na jeden dotaz jádra,
  celek 0,33× protože sonda kladla tři dotazy na řádek. Tvrdíme pokrytí.
- Dávka 98 (17.100.0, `a2a57f7`): brána privileged spouštění v jádře, parita
  86/86, 0,64×. Nález mimo port: reset na DHCP (`source=dhcp`) smlouva zamítá.
- Vzhled ani UI se nezměnily.

## Další krok

1. Dávka 100: zbývající fail-closed hranice ve stejné třídě – kandidátem je
   klasifikace akcí (`PrivilegedActions` / `HandledActions`), která rozhoduje,
   zda akce potřebuje elevaci; srovnatelně jako dávky 98 a 99 se měří, ne
   odhaduje, a portuje se jen to, co má lezet za hranicí.
2. Zákon portu (dávky 92/93/94/98/99): textové pravidlo nad stringem, který už
   volající drží, se neportuje pro čas – portable je to, co odstraní spuštění
   procesu, nebo to, co musí být na hranici fail-closed.
3. Co zbývá z textu: `GTweakLocalScriptService` sken `https?://…` a JSON/admise
   deníky – tam je nutná ruka strict JSON reader, crate `serde_json` nemá.
4. Na rozhodovací/mutační straně: zbývající nástroje jsou produkt nebo
   bezpečnostní brána (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`,
   `whoami /groups`); registry mutace zůstávají na trvanlivém zápisu.
5. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
6. Pokrytí (dotaz „co není v Rustu“): C# 162 946 ř., `MainWindow*.cs` 46 969 =
   vzhled, `Services/` 108 211; Rust 28 593 ř. / 359 unikátních exportů.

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
