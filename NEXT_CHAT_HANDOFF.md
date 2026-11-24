# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.103.0`, VerifiedRelease `17.102.0`, Installed `17.102.0.0` – tři
  různé skutečnosti, neodvozuj instalovanou verzi ze zdroje.
- Dávka 100 vydána jako 17.102.0: obsahový commit `8e1f680`, brána
  `RELEASE_OK total=134,87s` (`RELEASE_END_TO_END 198,58s`,
  `VERSION_BUMP_OK 17.102.0 -> 17.103.0`), CoreTests 24 v bráně + 92 cíleně
  = 116/116, QualityTests 43/43, instalátor SHA
  `D5C314004E34205B690139CFF02CB4A37F52B291DDEB8D7164A2DC56E3394AA3` /
  49 275 862 B (souběžně ověřen na Desktopu, DesktopInstallerCount 1).
  Instalace běžela `--silent-install` přes UAC; pod `-Verb RunAs` není exit kód
  k dispozici, proto se ověřuje výstupem: EXE `17.102.0.0`, HKLM `17.102.0`,
  DLL `BAB8719622CC1F0E10D6655E281D67CBFF332B6CD0509E3DC59A3C6E1E84F418` /
  772 608 B – v adresáři instalace shodná s `NATIVE_BUILD_OK` brány.
- Crate `13.21.0`, Runtime ABI `0x000D3D00`, `WorkerActionTablesAbi`
  `0x000D3D00`, `RuntimePolicyAbi` `0x000D1900`.
- Větve `publish/17.2.0-production`, po zápisu dokumentů record commit.

## Co dávka 100 udělala

- Tři klasifikační seznamy jsou data v jádře: `PrivilegedActions` (33 akcí jen
  s právy správce), `HandledActions` (37 akcí, které host dispatchuje) a
  `CriticalServiceDenylist` + `CriticalServiceFragments` (38 identit + 16
  podřetězců). Nové `worker_actions.rs` a `critical_service.rs`, každý se čtyřmi
  testy, a tři exporty; managed pravidla zůstala nedotčená jako fallback za `-1`
  v `WorkerPrivilegePolicy.RequiresElevation`, `WorkerHostService.IsHandledAction`
  a `AiSystemResourceManagerService.IsCriticalService`.
- Parita nad korporusem jmen: 583 verdiktů zodpovězených jádrem
  (ELEVATION 189 / HANDLED 226 / CRITICAL 168), 0 rozdílů, 6 odmítnutí. Aba se
  obousměrně porovnala s produkcí (33/37/38/16, 0 rozdílů) a 33/33
  privilegovaných akcí je zároveň dispatchovaných.
  Sonda `devtools/probe-worker-actions-native.ps1`.
- Poučení z měření (koriguje domněnku návrhu): `OrdinalIgnoreCase` nad U+007F
  neskládá aritmeticky a na tomto runtime **nesloží** `ſ`→`S` ani `ı`→`I`
  (`ascii_fold_would_mislead=0`). Skutečné rozlišení je ve dvou větvích
  `IsCriticalService`: větev s `ToLowerInvariant` rozloží U+212A na ASCII `k` a
  jméno `DIS`+U+212A je pro ni `disk` čili kritické, kdežto ignore-case větev ho
  jako kritické nevidí (`managed_branches_disagree=1`). Jádro si mezi větvemi
  nevybírá, proto odpovídá jen čistě ASCII.
- Další hazardy prokázané: text s vnitřní nulou předměstí zamítne 4/4 a syrový
  export by u 2 usekl jméno na `sfc` / `service-set` (stráž je účelná); null
  pointer je `-1` u všech tří dotazů; čtecí strop 1 048 575 platí přesně na
  hranici a jméno za stropem stále dostane managed verdikt.
- Není to zrychlení: 382 lookupů managed 0,027 ms proti jádru 2,105 ms
  (~5,5 µs na dotaz), port rozhodnutí přesunul, nezrychlil.
- Dávka 99 (17.101.0, `5feb0a7`): rozhodovací tabulka Default Guardu v jádře,
  4 356 verdiktů, 0 rozdílů.
- Vzhled ani UI se nezměnily.

## Další krok

1. Dávka 101: čti text, který ještě v Rustu není – `GTweakLocalScriptService`
   sken `https?://…` a JSON/admise deníky. Podmínkou je vlastný strict JSON
   reader (crate `serde_json` nemá), čtenář je znovu použitelný; publikuje se
   pokrytí, ne čas.
2. Zákon portu (dávky 92/93/94/98/99/100): textové pravidlo nad stringem, který
   už volající drží, se neportuje pro čas – portable je to, co odstraní
   spuštění procesu, nebo to, co musí být na hranici fail-closed.
3. Na rozhodovací/mutační straně: zbývající nástroje jsou produkt nebo
   bezpečnostní brána (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`,
   `whoami /groups`); registry mutace zůstávají na trvanlivém zápisu.
4. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
5. Pokrytí (dotaz „co není v Rustu“, přeříkáno po davce 100): C# 162 992 ř.,
   `MainWindow*.cs` 46 969 = vzhled, `Services/` 108 257; Rust 29 014 ř. a 362
   `#[no_mangle]` exportů (359 + 3 nové, žádné duplikované jméno).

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
