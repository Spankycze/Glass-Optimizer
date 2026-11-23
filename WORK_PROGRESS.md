## 17.98.0 - 24. 11. 2026, Dávka 95: Inventura ovladačů se čte v tomto procesu (vydáno jako 17.97.0)

- Měřeno: nativní průchod SetupAPI 110–160 ms (200 zařízení, 37 906 B) proti
  345–374 ms režii spuštění workeru z dávky 85. Worker dědí náš token, takže u
  čtení bez privilege přidává start procesu a nic navíc – totéž už v repozitáři
  tvrdí `InstalledAppService` o detailním skenu balíčků.
- `spanky_get_driver_inventory_utf8` má nový parametr `cancel`, který čte jednou
  na zařízení. Zrušený průchod odpoví `-1`, tedy žádný verdikt – zkrácený seznam
  se nikdy nepublikuje jako kompletní inventura. 400 čtení s předem nastaveným
  flagem: `-1` za 1,0–1,4 ms, počet handle 569 → 571. Zrušení 20 ms po startu:
  `-1` do 31,9 ms. Rozpočet 45 s je cooperativní, ne zabití dětského procesu.
- Důkaz in-process: `WORKER_PROXY_SMOKE_OK drivers=200 apps=81 services=294`.
- Odebral jsem i čtyři nezapojené read akce workeru (`apps`, `services`,
  `feature-state`, `feature-states`) – žádný volající v celém repozitáři. Padl
  s nimi `GetStatesLocalSnapshotAsync` a `WorkerExecutionContext.IsWorker`
  termín ve volbě detailního skenu.
- Záměrná změna chování: selhání `SetupDiGetClassDevsW` už nedává prázdnou
  inventuru (0 zařízení), ale `-1` a hlášku „NativeCore driver inventory is
  unavailable." Zrušení se od liší `token.ThrowIfCancellationRequested()`.
- `repair-scan` zůstává v workeru z měřitelného důvodu: jeho
  `--repair-worker-ipc-smoke` je součástí striktní brány
  (`tools/verify-repair-parallel.ps1`, voláno `build-release.ps1:535`) a kontroluje
  sedm oblastí přes deserializaci i vyřešení health stavu. Přesun by znamenal
  přepis brány, ne úsporu.
- Vydáno a nainstalováno: brána 122,43 s `RELEASE_OK`, CoreTests 116/116
  (265 ms), QualityTests 43/43, instalátor SHA
  `9DF06EA117CC49F3946D4756079D4FF9FF01CCF43854FDE2250D75F39662B4AC`, EXE i
  RuntimeHost `17.97.0.0`, HKLM `17.97.0`, DLL
  `B031D3A4757A73448225EB4D5149269EC2B22A916A407C0061BE60565456C236` / 733 184 B,
  commit `1761121`, crate `13.17.0`, ABI `0x000D3900` (mění se podpis exportu).

## Dávky 72-94 (17.76.0-17.96.0) – zkráceně

Detaily, čítače a nástrahy jsou v project auto-memory a v CHANGELOGu.

- 94 / 17.96.0 (`cdce16d`, `ad72090`): rádek `NTFS 8.3 names` bral číslici
  „volume state is: N" a popisoval ji škálou politiky, takže na C: hlásil
  „Enabled on all volumes" tam, kde `fsutil` dovozuje `DISABLED`. Teď čte
  kotvenou souhrnnou větu a bez ní je výsledek `Nezjištěno`; dvě zbylá pravidla
  pro číslice pryč z jádra. Proč u toho zůstává proces, je změřeno:
  `MountedDevices` má jen hodnoty, politika je jeden DWORD v
  `Control\Filesystem`; 12 ms teplé / 344 ms studené. Crate 13.16.0.
- 93 / 17.95.0 (`be708cc`, `d3c1bde`, `9273710`): pět textových otázek nad
  řetězcem, který už volající drží, přešlo do `tool_output.rs`; hranici slova
  hlídá `word_class_table.rs` s oraclem `[regex]'\b='` (liší se `U+200C`/
  `U+200D` oproti `\w`). 941 418 srovnání, 0 rozdílů = nic se nezrychlilo,
  port jen pokrytí. Crate 13.15.0, ABI `0x000D3800`.
- 92 / 17.94.0 (`5cad921`): tři kodeky místo vzorce na místě volání – CLIXML
  zpráva s kompletním `HtmlDecode` (253 entit), třída znaku pro název cache
  balíčku, přímý spouštěč `Run`; 1 332 004 srovnání, 0 rozdílů. Crate 13.14.0.
- 91 / 17.93.0 (`8ee5461`): pět otázek nad textem nástroje (`tool_output.rs`) –
  `bcdedit` hypervisor, BCD časování, přechodová IPv6, label architektury CPU,
  identifikátory souborů na Googlu; 948 597 srovnání, 0 rozdílů. Crate 13.13.0.
- 82-90 / 17.85.0-17.92.0 (`af030b8`…`dc3773c`): rozbalení `DisplayName`, cílový
  dotaz na identitu balíčku (398 identit, 45,9 → 0,30 ms), `powercfg /aliases`
  (33/33, 58,8 ms → 7,58 µs), `compact` (421/421), `wevtutil cl` (317 kanálů,
  27,94×), detail Debloateru bez druhé kopice aplikace, skupiny inventur,
  popisky a kodér tabulky `winget upgrade` (714 id, 322 řádků, 0 rozdílů).
  Crate 13.11.0-13.12.0.
- 72-80 / 17.76.0-17.84.0: úklid diagnostiky (45 markerů, 147,4 MB), bílé
  bliknutí při otevírání/zavírání (`hbrBackground` třídy `Win32Window`), zbylí
  read kandidáti uzavřeni měřením, DF test bez `ping.exe` (6,2 s → 0), memoizace
  `DebloatSearch.Normalize`, IPv4 zápis MTU (`642d200`), brána seedne Core
  (`RELEASE_HOST_PUBLISH_MS 3966 → 846`), `PlanLogos` bez dvojího WinRT čtení
  (275 → 191 ms), kořen balíčku z `PackageRootFolder` (81/81 ikon).

## Still open

- Co z textu zbývá: `DnsResolverCatalogService.ParseUpstreamSource` (sémantika
  `Uri.TryCreate`/`uri.Port`), `GTweakLocalScriptService` sken `https?://…` a
  JSON/admise deníky – tam je povinný předpoklad ruční strict JSON reader, crate
  `serde_json` nemá. U všech tří platí zákon dávky 92/93: pravidlo nad stringem
  v paměti nezrychlí, port se vyplatí jen tam, kde nahradí spuštění procesu.
- Read strana workeru je proměřená: `drivers` čte v tomto procesu,
  `apps`/`services`/`feature-state*` byly nezapojené a pryč, `repair-scan`
  zůstává kvůli bránovému IPC smoke. `DriverInventoryService.GetAsync` má
  jediného volajícího – `--worker-proxy-smoke`.
- Read strana celkem je měřeně uzavřená (dávky 68-93). V miss pasáži inventáře
  zbývá ~209 ms: `PublisherDisplayName` (3 ms, mimo registr), 21 resource-map
  fallbacků a psaní na disk (1-5 ms).
- Zbylé nástroje jsou produkt nebo bezpečnostní brána: `winget` (struktura jen
  v jeho COM API), `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` guard před extrakcí
  ovladačů, `whoami /groups` ověření tokenu, `GTweakLocalScriptService`
  spouští skripty uživatele. Registry mutace zůstávají na trvanlivém zápisu.
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  spuštěná nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API a je poslední; reálný čas otevření
  a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Produkční `debloat.log` nerozliší ~10 ms na inventurním pasu (rozptyl
  41-53 ms); měřitelná dávka musí počítat s řádovým efektem nebo sondou.
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91×,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
