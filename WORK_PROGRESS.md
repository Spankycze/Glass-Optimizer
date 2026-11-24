## 17.99.0 - 24. 11. 2026, Dávka 96: Aktivní schéma se při úklidu duplicit ověřuje bez procesu (vydáno jako 17.98.0)

- Měřeno: `powercfg.exe /getactivescheme` 20,2 ms (rozptyl 19–22,4 ms) proti
  0,101 ms za `PowerGetActiveScheme` v jádře = 200×; parita 20/20 shodných GUID,
  0 rozdílů.
- Aplikační cesta `guard → úklid duplicit` volala revalidaci procesem na každý
  kandidát. `EnsureGuardThenCleanupPerformanceDuplicatesAsync` teď bere delegát
  `tryRevalidateNative`, který zavolá už vydané
  `TryEnsureDuplicatePowerPlanDeletionStillSafeNative`; nástrojový read zůstává
  jako odpověď jádra bez exportu. Žádné nové ABI.
- Verdikt jde týmiž managed kontrolami (`EnsureDuplicatePowerPlanDeletionStillSafe`),
  mění se jen zdroj GUID – odmítnutí i text výjimky jsou stejné.
- Smoke 205 zůstal čistě in-memory: jeho delegát odpoví „jádro nepoví“, takže
  kontrakt kroků `guard → committed → read → remove` se nemění.
- Zamítnuto sondou, ne odhadem: `defrag.exe <disk> /A /U /V` (3 pevné disky,
  29,5–105,6 ms na launch) – na buildu 26300 neexistuje `defragapi.dll` a
  `defragproxy.dll` nabízí jen `DllGetClassObject`; verdikt je odpověď
  `defragsvc`, ne text, který by šel přečíst z registru.
- Pokrytí (ne rychlost): C# 168 689 ř. z toho `MainWindow*.cs` 46 969 = vzhled,
  `Services/` 107 964; Rust 26 690 ř. a 96 exportů.
- Vydáno a nainstalováno: brána 134,26 s `RELEASE_OK`, CoreTests 116/116,
  QualityTests 43/43, instalátor SHA
  `42642801DCC6894699BB686914E0DAB6E9B6EC3C5233BC91D326D6752F47988D`, EXE
  `17.98.0.0`, HKLM `17.98.0`, DLL beze změny
  `B031D3A4757A73448225EB4D5149269EC2B22A916A407C0061BE60565456C236` / 733 184 B,
  crate `13.17.0`, ABI `0x000D3900`, commit `16806ca`.

## Dávky 72-95 (17.76.0-17.97.0) – zkráceně

Detaily, čítače a nástrahy jsou v project auto-memory a v CHANGELOGu.

- 95 / 17.97.0 (`1761121`): inventura ovladačů se čte v tomto procesu – nativní
  průchod SetupAPI 110–160 ms proti 345–374 ms režii spuštění workeru. Export
  `spanky_get_driver_inventory_utf8` má `cancel` čtený jednou na zařízení a
  zrušený průchod odpoví `-1` = žádný verdikt. Pryč čtyři nezapojené read akce
  workeru a mrtvý `GetStatesLocalSnapshotAsync`; `repair-scan` zůstává, protože
  jeho `--repair-worker-ipc-smoke` je součástí striktní brány.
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
- Dvě „proces na položku" cesty, kterou tvrzení z dávky 93 o uzavření
  nezakryla: revalidace aktivního schématu (vyřešeno dávkou 96) a `defrag /A`
  (zamítnuto měřením). Inventura 175 launchů je jinak fallbacky a mutacemi.
- Read strana workeru je proměřená a uzavřená – další dávky jsou na
  rozhodovací, mutační a textové straně, ne na straně čtení.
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
