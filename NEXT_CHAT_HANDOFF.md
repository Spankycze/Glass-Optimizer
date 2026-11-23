# Next chat handoff

## Živý stav (24. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.98.0`, VerifiedRelease `17.97.0`, Installed `17.97.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,97 MB, SHA256 `9DF06EA117CC49F3946D4756079D4FF9FF01CCF43854FDE2250D75F39662B4AC`,
  HKLM `DisplayVersion=17.97.0`, EXE i RuntimeHost `17.97.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `B031D3A4757A73448225EB4D5149269EC2B22A916A407C0061BE60565456C236`, 733 184 B
  (shodné v Program Files i ve `src/SpankyhoOptimizer/Native`), crate `13.17.0`,
  Runtime ABI `0x000D3900`, `RuntimePolicyAbi` `0x000D1900`.
- Dávka 95 obsahový commit `1761121`; buildové artefakty (`CURRENT_STATE.md`,
  `Directory.Build.props`, `.ai-state/*`) patří record commitu.
- Brána 122,43 s (`RELEASE_OK`), CoreTests 116/116 (265 ms), QualityTests 43/43.

## Co dávka 95 udělala

- Inventura ovladačů se čte v tomto procesu, ne ve workeru. Rozhodlo měření:
  nativní průchod SetupAPI 110–160 ms (200 zařízení, 37 906 B) proti 345–374 ms
  režii spuštění workeru z dávky 85. Worker dědí náš token, takže u čtení bez
  privilege přidává jen start procesu – totéž už repozitář tvrdí
  (`InstalledAppService`) o detailním skenu balíčků.
- Tím je splněna podmínka z dávky 94: „v-process náhrada tvrdého zabití child
  procesu". `spanky_get_driver_inventory_utf8` má parametr `cancel` (čte se
  jednou na zařízení); zrušený průchod odpoví `-1`, tedy žádný verdikt, aby
  zkrácený seznam nunca byl publikován jako kompletní inventura. 400 čtení s
  předem nastaveným flagem: `-1` za 1,0–1,4 ms, handle 569 → 571 (neteče).
  Zrušení 20 ms po startu: `-1` do 31,9 ms. 45s rozpočet je cooperativní.
- Odebrány čtyři nezapojené read akce workeru (`apps`, `services`,
  `feature-state`, `feature-states`) – v celém repozitáři bez volajícího –
  a s nimi mrtvý `GetStatesLocalSnapshotAsync` a `IsWorker` termín ve volbě
  detailního skenu. Guard `IsWorker` v `WindowsFeatureStateService` zůstal:
  tweak příkazy se uvnitř workeru reálně spouštějí (`CatalogService.cs:206`).
- Záměrná změna chování: selhání `SetupDiGetClassDevsW` nedává prázdnou
  inventuru, ale `-1` + „NativeCore driver inventory is unavailable.";
  zrušení se liší `token.ThrowIfCancellationRequested()`.
- `repair-scan` zůstává v workeru z měřitelného důvodu: jeho
  `--repair-worker-ipc-smoke` je součástí striktní brány
  (`tools/verify-repair-parallel.ps1`, voláno `build-release.ps1:535`) a kontroluje
  sedm oblastí přes deserializaci i vyřešení health stavu. Přesun = přepis brány.
- Důkaz: `WORKER_PROXY_SMOKE_OK drivers=200 apps=81 services=294`.

## Další krok (v pořadí, bez nového rozhodnutí)

1. Kandidáti, co zůstávají managed, jsou uzavřeni zákonem dávky 93 (textové
   pravidlo nad stringem v paměti neurychluje): `DnsResolverCatalogService.ParseUpstreamSource`,
   `GTweakLocalScriptService` sken `https?://…`, JSON/admise deníky,
   `debloat-repair-log.txt`. Otevřít se smí jen ten, u čeho sonda prokáže, že
   port nahrazuje spuštění procesu. Inventura 175 launchů už žádné
   „proces na položku" nenašla.
2. Read strana workeru je proměřená a uzavřená – další dávky jsou na
   rozhodovací, mutační a textové straně, ne na straně čtení.
3. Debloater zůstává na deployment API a je poslední; reálný čas otevření
   a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
4. Cyklus: změna → cílená sonda na `src/.../Native/Spanky.NativeCore.dll` pod
   `pwsh` 7 → blok CHANGELOG **před** bránou → scopový commit →
   `build-release.ps1` pod `pwsh` 7 → `--silent-install` přes UAC → EXE/DLL/HKLM
   → `get-live-project-state.ps1 -AsJson` → řádek 1 WORK_PROGRESS na nové
   Source číslo → record commit.

## Neměnit

- Čtyři AC hodnoty `Never` (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v
  `PerformanceProfilesService` i ve čtyřech `call :ensure`
  `PowerPlanGuardService.BuildGuardScript`; živý power plán nedotknout.
- Žádná diagnostická novinka v UI; žádná nová testová souborová rozšíření
  (CoreTools 9 zdrojů / 116 testů = 24 v bráně + 92 cíleně, Quality 43 zvlášť).
- `PrivilegedActions`, `ServiceSafetyService`, `TaskSafetyService`,
  `IsProtectedPackageName` a ochranné read-back zůstávají managed.
- Žádné živé zásahy do NIC/DNS/registru/driverů/služeb, žádná RAM optimalizace.
- XAML a `MainWindow*` code-behind (vzhled) neměnit; shell zůstává WinUI 3.
- `tools/Spankyho.QualityTests/SourceArchitectureTests.cs` hlídá: řádek 1
  `WORK_PROGRESS.md` musí sedět na `SpankyVersion` z `Directory.Build.props`
  (po bráně už nové číslo), `DriverInventoryService.cs` max. 1×
  `.GetAwaiter().GetResult()`, `pnputil /export-driver` přes
  `PrivilegedProcessRunner`.
