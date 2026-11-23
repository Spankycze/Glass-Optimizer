## 17.90.0 - 23. 11. 2026, Dávka 86: Debloater se ptá na jednu identitu (vydáno jako 17.89.0)

- Odebrání balíčku dvakrát vyjmenovalo všechny balíčky všech uživatelů
  (ověření cíle na privilegovaném prahu + read-back), aby odpovědělo stav
  jedné identity. `InstalledAppService.FindRegisteredPackage` /
  `IsPackageRegistered` nyní kladou otázku přes `FindPackage(fullName)`
  resp. `FindPackageForUser(sid, fullName)`; `IsPackageInstalledAsync`
  a `WorkerMutationService.RemovePackageAsync` používají týž zdroj.
- Sonda `devtools/probe-package-lookup-parity.ps1` (398 identit, 0 rozdílů,
  0 chyb): 124 strojových registrací, 113 registrací aktuálního uživatele,
  všech 207 klíčů AppModel Repository (včetně 94, jejichž balíček už
  registrovaný není – přesně stav po odebrání), 80 verzově pozměněných jmen,
  která nikdy neexistovala, a 100 jmen v jiných písmenech. Čas: strojový výčet
  45,9 ms proti 0,30 ms na cílený dotaz (154×), výčet uživatele 6,6 ms proti
  0,33 ms (20×).
- Uzavřeno měřením, žádný kód: AppModel Repository nemůže registraci
  zastoupit – 19 registrovaných resource balíčků klíč nemá, 94 klíčů přežívá
  bez registrace a 18 z nich neexistuje ani na disku. Deployment API se
  shoduje s výčtem bez výjimky, klíč by lhal oběma směry.
- Detekce DWORD tweaků dotazovala týž klíč podruhé na typ, přestože typ nese
  návratová hodnota (`DWord` je jediný typ, který vrací `int`). Jedna dotaz
  v `TweakEngine.DetectRegistryHive`, obou větvích `TweakFactory.Dword`
  a read-back `DwordEnabled`. Sonda `devtools/probe-tweak-detect-native.ps1`
  na 168 řádcích výrobní tabulky: 0 rozdílů verdiktů (105/13/43/7),
  1,75 → 1,40 ms = **1,25×**. Nativní čtení jedné hodnoty 3,12 ms = **0,56×**
  (otevírá každou cestu od kořene, kdežto řízená drží rodiče) → read cesta
  zůstává managed, žádné nové ABI.
- Jádro beze změny (`NATIVE_CACHE_HIT`), crate 13.10.0, ABI `0x000D3300`,
  DLL `FDE8F520…BEAE` / 680 960 B i v Program Files. CoreTests 116/116,
  QualityTests 43/43. Čtyři hodnoty `Never` beze změny, živý plán ani registry
  se měněny nebyly, žádná živá odinstalace.
- Vydáno a nainstalováno jako **17.89.0** (commit `28508e2`): brána 140,85 s,
  instalátor SHA `001949BB…3F33`, EXE i RuntimeHost `17.89.0.0`,
  HKLM `17.89.0`, Source `17.90.0`.

## Dávky 72-85 (17.76.0-17.88.0) – zkráceně

Detaily, čítače a nástrahy jsou v project auto-memory a v CHANGELOGu.

- 85 / 17.88.0 (`857c0aa`): `spanky_get_power_alias_rows_utf8` místo
  `powercfg /aliases` – 33 řádků `SYMBOL\tguid`, 58,8 ms proti 7,58 µs =
  7 757×, parita 33/33, token→GUID 15/15, sizing `-1621`.
- 84 / 17.87.0 (`fc57413`): `spanky_set_ntfs_compression` místo
  `compact /C|/U`; parita 421/421, 1,32-1,51×; mutace nemá sizing mód.
- 83 / 17.86.0 (`2cf21fa`): `EvtClearLog` místo `wevtutil cl`; 317 kanálů,
  0 rozdílů, 150 ms proti 4 181 ms = 27,94×.
- 82 / 17.85.0 (`af030b8`): `spanky_resolve_indirect_string_utf8` rozbaluje
  `DisplayName`; 59/81 přijato, 131 → 45 ms studený, ABI `0x000D3000`.
- 81 / 17.84.0 (`fb0bab9`): kořen balíčku z `PackageRootFolder`; 79/81 kořenů,
  81/81 ikon, miss pasáž 249 → 209 ms.
- 80 / 17.83.0 (`a2559f4`): `PlanLogos` bez dvojího čtení; 275 → 191 ms
  studený, alokace 495 096 → 338 128 B.
- 79 / 17.82.0 (`64e2116`): brána seedne Core → `MSB3030` pryč,
  `RELEASE_HOST_PUBLISH_MS 3966 → 846`.
- 78 / 17.81.0 (`642d200`): IPv4 zápis MTU (legacy `SitePrefixLength=64`,
  chyba 87) – při AF_INET se posílá nula.
- 77 / 17.80.0: memoizace `DebloatSearch.Normalize`, 0,49 ms + 235 543 B na
  kláves → 0,07-0,09 ms; přes FFI by se jen kopírovaly texty.
- 76 / 17.79.0: DF test bez `ping.exe` (6,2 s → 0; 1 026 → 4 ms).
- 72-75 / 17.76.0-17.78.0: úklid diagnostiky (45 markerů, 147,4 MB), bílé
  bliknutí při otevírání/zavírání (`hbrBackground` třídy `Win32Window`),
  zbylí read kandidáti uzavřeni měřením.

## Still open

- Produkční `debloat.log` nerozliší ~10 ms na inventurním pasu (rozptyl
  41-53 ms); měřitelná dávka musí dopředu počítat s řádovým efektem nebo
  kompilovanou sondou.
- Read strana je měřeně uzavřená: 68 zdroj, 69 produkční časy, 71 davkové
  procesy, 75 zbylí kandidáti, 76 nástrojová strana, 80 dvojí čtení, 81 kořen,
  82 název, 86 cílený dotaz na registraci i jednodotazová detekce, 87 JSON
  kodek trvalých cache. Kodek uzavřen z výrobní logiky: `DEBLOAT_DETAIL_FAST_REFRESH
  summaryMs=55 totalMs=62` zahrnuje čtení 41 KB souhrnu i 14 KB mapy log, tedy
  kodek + čtení ≤ 7 ms z celého pasu – pod publikovatelným prahem. V miss
  pasáži inventáře zbývá ~209 ms: `PublisherDisplayName` (3 ms, mimo registr),
  21 resource-map fallbacků a psaní na disk (1-5 ms).
- Zbylé nástroje jsou produkt nebo bezpečnostní brána: `winget` (struktura jen
  v jeho COM API), `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` guard před extrakcí
  ovladačů, `whoami /groups` ověření tokenu, `GTweakLocalScriptService`
  spouští skripty uživatele. Jejich mutace se nedají
  dokázat bez živého zásahu, který pravidla zakazují; registry mutace zůstávají
  na trvanlivém zápisu (6,7 µs zápis proti 1 550 µs zápis souboru).
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  v `finally` spuštěna nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API a privilegovaném workeru – enumeraci
  registrací nic spravovaného nenahradí; strážné brány, čtecí cesty i ochranná
  omezení se nemění, žádné živé odinstalace.
- Zbylá největší položka Debloateru není port: priviligovaný detailní pas trvá
  p50 727 ms, kdežto týž scan uvnitř workeru 162-225 ms ⇒ spuštění procesu a
  IPC jsou 293-416 ms (40 %). Snížit to znamená stálý privilegovaný host,
  tedy rozhodnutí o bezpečnostním modelu – ne samovolnou změnu.
- Vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91×,
  65 selhání `Missing --worker-out` s `Environment.Exit(70)`, `CrashDumpService`
  bez retenčního okna.
- Žádná nová diagnostická UI; dávky 76-86 mění jen rozhodovací, čtecí,
  sestavovací nebo mazací cestu.
