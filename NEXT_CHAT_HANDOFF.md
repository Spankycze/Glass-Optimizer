# NEXT_CHAT_HANDOFF

## Živý stav (ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.99.0`, VerifiedRelease `17.98.0`, Installed `17.98.0.0` – tři
  různé skutečnosti, nenavozuj instalovanou verzi ze zdroje.
- Za dávku 96: commit `16806ca`, brána `RELEASE_OK total=134,26s`, CoreTests
  116/116 (24 v bráně + 92 cíleně), QualityTests 43/43, instalátor SHA
  `42642801DCC6894699BB686914E0DAB6E9B6EC3C5233BC91D326D6752F47988D` / 46,97 MB,
  `RAW_EXIT=0`, EXE `17.98.0.0`, HKLM `17.98.0`, DesktopInstallerCount 1.
- DLL `B031D3A4757A73448225EB4D5149269EC2B22A916A407C0061BE60565456C236` /
  733 184 B – beze změny (dávka 96 je jen C#), crate `13.17.0`,
  Runtime ABI `0x000D3900`, `RuntimePolicyAbi` `0x000D1900`.
- Větve `publish/17.2.0-production`, pracovní strom čistý.

## Co dávka 96 udělala

- Nalezla a zavřela poslední nepodmíněný launch na položku v mutační cestě:
  revalidaci aktivního schématu při úklidu duplicitních power plánů.
  `powercfg.exe /getactivescheme` = 20,2 ms (19–22,4) proti 0,101 ms za
  `PowerGetActiveScheme` v jádře, 200×; parita 20/20 shodných GUID, 0 rozdílů.
- `EnsureGuardThenCleanupPerformanceDuplicatesAsync` (Part02) má nový delegát
  `tryRevalidateNative`; volá už vydané
  `TryEnsureDuplicatePowerPlanDeletionStillSafeNative`, takže se nemění žádné
  ABI. Nástrojový read zůstává jako odpověď jádra bez exportu (fallback, ne
  dvojí práce).
- Bezpečnostní sémantika je identická: verdikt pouští týmiž managed kontrolami,
  jen GUID má jiný zdroj. Odmítnutí a text výjimky se nemění.
- Smoke 205 (`RunPerformanceGuardCommit205Smoke`) zůstal čistě in-memory –
  delegát odpoví „jádro nepoví“, aby se kontrakt kroků
  `guard → committed → read → remove` nepřepisoval.
- Zamítnuto po sondě: port `defrag /A`. 3 pevné disky, 29,5–105,6 ms na launch;
  `defragapi.dll` na buildu 26300 neexistuje, `defragproxy.dll` exportuje jen
  `DllGetClassObject`, verdikt je odpověď `defragsvc` ⇒ nástroj zůstává.

## Další krok

1. Zákon portu (dávky 92/93/94): textové pravidlo nad stringem, který už
   volající drží, se neportuje – portátil je jen to, co odstraní spuštění
   procesu, nebo to, co musí být na hranici fail-closed. Predikovatelnost je
   O(n), SIMD prefix proti tomu nevyhraje.
2. Co zbývá z textu: `DnsResolverService`/`DnsResolverCatalogService`
   `ParseUpstreamSource` (sémantika `Uri.TryCreate`/`uri.Port`),
   `GTweakLocalScriptService` sken `https?://…`, JSON/admise deníky – u třetí
   bez `serde_json` v crate, tedy ruční strict reader.
3. Na rozhodovací/mutační straně: zbývající nástroje jsou produkt nebo
   bezpečnostní brána (`winget`, `dism`, `sfc`, `pnputil`, `bcdedit`, `tar -tf`,
   `whoami /groups`); registry mutace zůstávají na trvanlivém zápisu.
4. Debloater je poslední podle priority uživatele; reálný čas otevření a
   vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
5. Pokrytí (dotaz „co není v Rustu“): C# 168 689 ř., `MainWindow*.cs` 46 969 =
   vzhled, `Services/` 107 964; Rust 26 690 ř. / 96 exportů.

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
