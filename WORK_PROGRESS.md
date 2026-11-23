## 17.86.0 - 23. 11. 2026, Dávka 82: název balíčku rozbaluje shell nativně (vydáno jako 17.85.0)

- Po dávce 81 zůstalo `Package.DisplayName` na projekci a maršaluje se znovu pro
  každý nový objekt: sondou 36-40 ms teplý a 111-131 ms studený nad 81 pending
  balíčky.
- AppModel Repository u klíče `PackageFullName` ukládá i `DisplayName` – obchody
  jako hotový text, systémové balíčky v shell indirektní podobě
  (`@{…?ms-resource://…}`). Nový export `spanky_resolve_indirect_string_utf8`
  váže `shlwapi!SHLoadIndirectString` z `System32` (dyn. navázání, žádná import
  tabulka). Runtime ABI `0x000D3000`, C# konstanta `ShellIndirectStringAbi`.
- Fail-closed pravidlo (`InstalledAppService.ReadDisplayName`): hodnota se přijme
  jen neprázdná a bez `ms-resource:` prefixu; jinak autoritou zůstává projekce.
  `TryRepositoryValue` je nyní společné čtení pro kořen i název.
- Sonda (`%TEMP%\d82probe`, výrobní tvar, 6 čtenářů, projekce maršalovaná
  zvlášť v každém pasu): 59/81 přijato, **0 přijatých rozdílů**, 21 fallback
  kvůli identifikátoru zdroje, 1 bez cached hodnoty. Studený proces
  131 → 45 ms, teplý 36-40 → 23-24 ms. `PublisherDisplayName` v registru není
  (81/81 jen z projekce, 3 ms) → zůstává managed.
- Produkce po instalaci: první (studený) `logos=False` pas 158-173 ms → 112 ms.
  Tepelný rozptyl tohoto markeru byl i před změnou 41-53 ms, tedy ~10ms rozdíl
  v logu rozlišit nelze – důkaz drží sonda, ne log. `logoMisses=81` pas 262 ms
  proti dřívějším 209-370 ms (shodné zahrnované zkreslení).
- Vydáno a nainstalováno jako **17.85.0** (commit `af030b8`): brána 137,66 s,
  instalátor SHA `C72B1936…9680A`, EXE i RuntimeHost `17.85.0.0`, HKLM `17.85.0`,
  jádro `ECC42C82…965BBB` / 669 184 B. CoreTests 116/116, QualityTests 43/43.

## Dávky 72-81 (17.76.0-17.84.0) – zkráceně

- 81 / 17.84.0 (`fb0bab9`): kořen balíčku z `PackageRootFolder` v AppModel
  Repository místo `InstalledLocation` (0,85 ms/bal), guard na `AppxManifest.xml`
  (2 balíčky mimo store → fallback). 79/81 shodných kořenů, 81/81 cest k ikoně,
  miss pasáž 249 → 209 ms. Žádné nové ABI.
- 80 / 17.83.0 (`a2559f4`): `PlanLogos` četla `InstalledLocation` a `Package.Id`
  dvakrát; 275 → 191 ms studený, alokace 495 096 → 338 128 B, 0 rozdílů.
- 79 / 17.82.0 (`64e2116`): RuntimeHost publish v bráně vždy spadl na `MSB3030`
  (P2R na Core i s `BuildProjectReferences=false`); brána nyní kopíruje čerstvé
  Core (`RELEASE_HOST_CORE_SEEDED`), `RELEASE_HOST_PUBLISH_MS 3966 → 846`.
- 78 / 17.81.0 (`642d200`): `spanky_try_set_interface_mtu` pro IPv4 padal vždy
  (`GetIpInterfaceEntry` vrací legacy `SitePrefixLength=64`, zápis >32 = chyba
  87). Při AF_INET se posílá nula; důkaz idempotentní sondou.
- 77 / 17.80.0: `DebloatSearch.Normalize` memozi složení bez diakritiky
  (limit 4096) – 0,49 ms a 235 543 B na kláves → 0,07-0,09 ms, verdikty
  2 100/2 100. Není port – přes FFI by se kopírovaly texty.
- 76 / 17.79.0: DF test modernizátoru bez `ping.exe` (6,2 s → 0, 1 026 → 4 ms),
  read-back a vrácení hodnoty v `finally`.
- 72-75 / 17.76.0-17.78.0: úklid diagnostiky (45 markerů, 147,4 MB), bílé
  bliknutí při otevírání/zavírání (`hbrBackground` třídy `Win32Window`),
  zbylí read kandidáti uzavřeni měřením.

## Still open

- Produkční `debloat.log` nedokáže rozlišit ~10 ms na inventurním pasu
  (rozptyl 41-53 ms); příští měřitelná dávka musí mít efekt řádově větší nebo
  důkaz v kompilované sondě.
- Read strana je měřeně uzavřená: 68 zdroj, 69 produkční časy, 71 davkové
  procesy, 75 zbylí kandidáti, 76 nástrojová strana, 80 dvojí čtení, 81 kořen,
  82 název. V miss pasáži zbývá ~209 ms: `PublisherDisplayName` (3 ms, mimo
  registr), 21 resource-map fallbacků a psaní na disk (1-5 ms).
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  v `finally` zatím spuštěna nebyla (důkaz je idempotentní zápis).
- GTweak zůstává; strážné brány, čtecí cesty i ochranná omezení se nemění,
  žádné živé odinstalace.
- Vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91×,
  65 selhání `Missing --worker-out` s `Environment.Exit(70)`, `CrashDumpService`
  bez retenčního okna.
- Žádná nová diagnostická UI; dávky 76-82 mění jen rozhodovací, čtecí nebo
  sestavovací cestu.
