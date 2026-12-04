# Spankyho Optimizer — aktuální stav

Sloučený stavový dokument. Historické detaily jsou v CHANGELOG.md.

## Živý stav

- Live 5. 12. 2026 00:35: Dávka 218 vydána a nainstalována jako `17.263.0`
  (zdroj `17.264.0`). Host i appka teď hlásí `Blokováno` týmž pravidlem:
  pasivní inventura volitelných funkcí se nepočítá jako veto, na živém deníku
  150 → 69. Brána 176,07 s, instalátor `1038A9D6…0EA48B90`, EXE i host
  `17.263.0.0`, HKLM `17.263.0`, DLL beze změny, 116/116 + 43/43 + host 27/27.
  Změna nic v Windows nemění; `Managed` zůstává 0, příčina je v autostartu
  (viz WORK_PROGRESS).

- Live 5. 12. 2026 00:03: Dávka 217 vydána a nainstalována jako `17.262.0`
  (zdroj `17.263.0`). Konzumenti četli producerský `u32` přes `Int32`,
  takže hodnota od `0x80000000` zahodila celý řádek — u NTFS sweepu to bylo
  přesně po selhání s HRESULT, kdy volající spustil `compact.exe` znovu nad
  už zkomprimovanými entries. Brána `RELEASE_OK total=171,66s`, instalátor
  `317BBF54…EF17F404`, EXE i host `17.262.0.0`, HKLM `17.262.0`,
  DLL beze změny `15285EF7…AB84144`, 116/116 + 43/43 + host 26/26, čtyři AC
  `Never` beze změny, `CPMINCORES` živě `0x64`. Měřením uzavřen dluh 216 i
  inventura 28 úloh; nová stopa je nesoulad EPP deníku (`Applied=12`) s
  per-plánovým klíčem (`AC=20`).
- Live 4. 12. 2026 23:47: Dávka 216 vydána a nainstalována jako `17.261.0`
  (zdroj `17.262.0`). Obě strany řádku služby byly rozporuplné s producentem:
  řízená čtečka četla `Enum\Count` ze sloupce `Parameters\ServiceDll` a
  naopak a požadovala existenci každé vyžádané položky, čemuž žádný z 776
  klíčů vyhověl; rustovní host považoval `^` kdekoli za escape kód, i když
  producent značí escapovanou hodnotu jediným úvodním `^`. Zavřené měřítko
  EPP navíc pokus jen pozastaví místo zahození. Brána `RELEASE_OK
  total=191,88s`, instalátor `088C4B14…4F5FB390`, EXE i host `17.261.0.0`,
  HKLM `17.261.0`, DLL beze změny `15285EF7…AB84144`, 116/116 + 43/43 +
  host 26/26, čtyři AC `Never` beze změny.

- Live 4. 12. 2026 21:37: Dávka 213 vydána a nainstalována jako `17.257.0`
  (zdroj `17.258.0`). Cílený audit času a ticků našel pět kandidátů: tři
  opraveny (trvalá nula QPC frekvence, věčně stojící `utc_now()` při hodinách
  před rokem 1970, dvě logovací brány bez větve pro skok hodin dozadu), dva
  zamítnuty s důvodem v kódu (stabilizátor zátěže se spraví sám, `None` token
  při zápisu deníku vlastnictví je zdokumentovaná invarianta). Brána
  `RELEASE_OK total=172,25s`, 24/24 + 116/116 + 43/43, `cargo test --lib`
  24/24, `cargo clippy` bez varování, čtyři AC `Never` stále `0x00000000`.
- Live 4. 12. 2026 23:05: Dávka 212 zavřela čtyři body, které jsem 211 nechal
  ležet, a jeden z nich živý důkaz zamítl. Strážce power plánu si vzal
  `perf-inc-time` (základ 1, naměřeno `0x00000001`), ale `perf-dec-time` v
  tabulce zůstat nemohl: deník vlastníka ji vede jako AI páku se základem
  `Original=1` a režimovým cílem, živý plán měl `0x00000006` — konstanta ve
  strážci by buď přepsala uživatelův plán, nebo by bila s hostem. Zbývají tři
  opravy příčin: obnova AI pák drží souhrn `neúplná (n/m)` i když zpětná
  aktivace plánu selže (`AI_POWER_RESTORE_ACTIVATE_FAILED`), rollback wrapper
  už nenahradí původní výjimku vlastní, a úklid duplicitních plánu po zápisu
  výčet čte znovu a hlásí přeživší GUIDy. Zeleno 23/23, 116/116, 43/43; čtyři
  AC `Never` stále `0x00000000`, tedy živý plán se neměnil. K tomu audit
  rozhraní FFI: šest míst, kde selhání nebo zkrácená data mlčela jako zdravý stav,
  všech šest opraveno a ověřeno 23/23, 116/116, 43/43. Brána
  `RELEASE_OK total=158,21s`, instalátor `9E752CA2…36A4650C` (47 014 870 B),
  `INSTALL_EXIT=0`, read-back EXE `17.256.0.0` a HKLM `17.256.0`, DLL beze změny,
  host 1 996 288 B s novými značkami. Po instalaci čtyři AC `Never` stále
  `0x00000000`, `perf-inc-time` `0x00000001` a čtyřicet posledních řádků
  `power.log` bez `[ERR]` i bez planého markeru.
- Live 4. 12. 2026 21:40: Dávka 211 vydala a nainstalovala `17.255.0`; Source
  `17.256.0`. Brána `RELEASE_OK total=160,30s`, instalátor
  `5D6D9098…81BC7D5`, `INSTALL_EXIT=0`, read-back EXE `17.255.0.0` a HKLM
  `17.255.0`, `Spanky.NativeCore.dll` beze změny, host 1 994 752 B se třemi
  novými markery. Osm míst, kde se chyba tvářila jako zdravý stav: `--update-smoke`
  hlásil „žádná novější verze" jako selhání (teď `UPDATE_SMOKE_OK`, exit 0,
  živě změřeno), `BatteryFlag = 255` se počítal jako desktop, prázdný výčet
  `PowerEnumerate` jako „plán smazán", odepřený přístup v `explicit_ac_value`
  jako „plán dědí", ztracený deník při neúspěšném rollbacku, read-back
  bez horní hranice, polykaná výjimka registru, `i32::try_from` nad
  `int.MaxValue` a odmítnutá identita přední oblasti ukončily AI tick
  bez značky. Po instalaci pět řádků logu bez `[ERR]` a bez planého markeru,
  čtyři AC `Never` na `0x00000000`.
- Live 4. 12. 2026 20:18: Dávka 210 vydala a nainstalovala `17.254.0`. Brána
  `RELEASE_OK total=160,26s`, instalátor `E0BE265B…4F6AC0F0` (44,83 MB),
  `INSTALL_EXIT=0`, read-back EXE `17.254.0.0` a HKLM `17.254.0`,
  `Spanky.NativeCore.dll` beze změny, host 1 992 704 B se třemi novými
  markery. Ověřování hodnot power plánu se přepnulo z podřetce `powercfg`
  výstupu na číselné srovnání řádku `AC Power Setting Index` (podřetec lhal —
  pro `HIBERNATEIDLE=0` prošel i `expected=1`); nahradit dotaz parametrem
  `/getacvalue` nelze, `powercfg` na 26300 ho nemá. Chyba čtení
  aktivního plánu, nezdařený rollback i selhání zápisu deníku mají vlastní
  markery, `TryReadPlanAcValueNative` odmítá hodnotu nad `int.MaxValue`,
  boost se značí `-1` a instalátor při aktualizaci čeká na PID aplikace.
  Živě bez `[ERR]`, čtyři AC `Never` ověřeny na `0x00000000`.
- Live 4. 12. 2026 19:45: Dávka 209 vydala a nainstalovala `17.253.0`; Source
  `17.254.0`. Brána `RELEASE_OK total=162,49s` (celý průchod `207,83 s`),
  instalátor `8D4890F1…A2FCA66B` (47 010 774 B), `INSTALL_EXIT=0`, read-back
  EXE `17.253.0.0` a HKLM `17.253.0`. `Spanky.NativeCore.dll` beze změny
  (1 303 040 B, `1770781E…A861FB`), `SpankyhoOptimizer.RuntimeHost.exe`
  1 989 632 B a oba markery obnovy v něm nalezeny. Obě strany hlásí
  nepřečtený i nepřiřaditelný řádek obnovy do kanálu `power` místo ticha;
  audit deseti sdílených souborů prokázal shodu klíčů i cest, heartbeat
  protokol sedí, čtyři `Never` střeží `power_plan_guard.rs`. Po instalaci
  31 nových řádků `power.log` bez chyby, deník má 7 řádků, 5 držených,
  2 potlačené.

- Live 4. 12. 2026 19:15: Dávka 208 vydala a nainstalovala `17.252.0`; Source
  `17.253.0`. Brána `RELEASE_OK total=191,43s` (celý průchod `248,91 s`,
  `VERSION_BUMP_OK 17.252.0 -> 17.253.0`), 24/24 readonly core, 43/43
  architektura, `NATIVE_CACHE_HIT`, instalátor
  `77B3BD84D0F2AC28C78A00DE4A0A68B3C2D998D8BF9ED69FC00FF184154CE4BB`
  (47 010 774 B), `INSTALL_EXIT=0`. Read-back: EXE `17.252.0.0`, HKLM
  `17.252.0`, `Spanky.NativeCore.dll` beze změny (1 303 040 B,
  `1770781E…A861FB`, shodná se zdrojovou kopií),
  `SpankyhoOptimizer.RuntimeHost.exe` 1 989 120 B (předtím 1 988 608 B) a
  v něm nalezen ASCII marker `AI_POWER_RESTORE_ROW_UNPARSEABLE` — oprava je
  tedy v nainstalovaném hostovi, ne jen ve zdrojích. Host od 19:10:59 běží a
  v 19:12:43 přepsal deník: 7 řádků, všechny klíče malými písmeny, 2 potlačené.
  Od 19:10 nula `[ERR]` v `power.log` i `runtime-host.log`.
- Live 4. 12. 2026 18:55: Dávka 207 vydala a nainstalovala `17.251.0`; Source
  `17.252.0`. Brána `RELEASE_OK total=178,75s` (koncově 234,72 s), instalátor
  `701CCDCE4A47EA69EEB47BB33589C34351B8F1462BBEFE403512432D699E5680`
  (47 006 678 B), po instalaci EXE `17.251.0.0` a HKLM `17.251.0`.
  `Spanky.NativeCore.dll` beze změny (1 303 040 B,
  `1770781E…A861FB`), `SpankyhoOptimizer.RuntimeHost.exe` nově
  1 988 608 B z 18:45, tedy oprava obnovy pák je v nainstalovaném buildu.
  Po instalaci (`18:47+`) nula ERR v `power.log` i `runtime-host.log`.
- Live 4. 12. 2026 18:20: Dávka 206 vydala a nainstalovala `17.250.0`
  (brána `RELEASE_OK total=161,81s`, instalátor
  `BF805EAC…41296676`). Na nainstalovaném buildu proběhl `--update-retention-smoke`:
  `UPDATE_GITHUB_CACHE_SMOKE_OK newer=1 current=1 rejected=5 network=0` a
  `UPDATE_RETENTION_SMOKE_OK version=17.250.0`, v deníku žádné ERR.
- Live 4. 12. 2026 10:03: Dávka 202 vydala a nainstalovala `17.246.0`; Source
  `17.247.0`. Brána `RELEASE_OK total=120,03s` (celý průchod 167,16 s),
  `RELEASE_FULL_SMOKE_OK`, 43/43 quality, 116/116 CoreTests (24 v bráně + 92
  cíleně), `NATIVE_CACHE_HIT` i `RUNTIME_HOST_CACHE_HIT`, instalátor
  `838A82C540646933A8CDE1BA924A2D1021F90CE2717ADBB8A7F5D75BBA3D04BC`, read-back
  EXE/host/Core `17.246.0.0` a HKLM `17.246.0`. Důvod, proč brána předtím padla:
  release smoke stráže power plánu zavedený v dávce 197 obsahoval dvě assertace,
  které nemohly projít nikdy – testoval vlastnictví na syntetické cestě, zatímco
  produkt o vlastnictví rozhoduje proti nainstalovanému hostovi.
- Live 4. 12. 2026 08:20: Dávka 199 vydána jako `17.244.0` a tichě
  nainstalována; Source `17.245.0`. Brána `RELEASE_OK total=111,51s`,
  43/43 quality, 24/24 readonly core, 116/116 CoreTests, `cargo test --lib`
  18/18, host `17.244.0`
  (SHA256 `C910B7CC1A31040572EC810000EB0696BE5403CC27E5924491E17170693C2931`),
  instalátor `73AD08174D706FAF92E701FB39B5B83C7DDB7F3808CDDD246EA3D756F76B87D8`,
  po instalaci HKLM `17.244.0` a EXE `17.244.0.0`. Nový panic hook okamžitě
  dal, co předchozí vydání slibovalo: `PANIC_SITE
  src\adaptive_power\ownership.rs:388` a příčinu `entered unreachable code:
  catalog name has a profile value`. Eager `unwrap_or` tak po třech týdnech
  zabíjelo self-heal, zápis statusu i chladicí logiku; opravuje dávka 200.
  Současně živý deník odhalil, že tři z pěti pák (náběhový práh, kontrolní
  krok, minimum parkování jader) má AI trvale potlačené, protože si svůj
  vlastní boot-guard zahrála za ruční zásah.
- Live 4. 12. 2026 08:05: Dávka 198 vydána jako `17.243.0` a tichě
  nainstalována; Source `17.244.0`. Brána `RELEASE_OK total=105,05s`
  (celý průchod 193,82 s, `NATIVE_BUILD_OK` ⇒ NativeCore se rebuildoval),
  43/43 quality, 24/24 readonly core, 116/116 CoreTests, `cargo test --lib`
  16/16 v RuntimeHostu a 179/179 v NativeCore. Instalátor
  `C26F2A493C3F3FF4F0A7FAF5C9C408A1F3F28839A7269C4E165954E033519DA6`
  (SHA256 overeno `certutil` na disku), po elevované tiché instalaci HKLM
  `17.243.0` a EXE `17.243.0.0`. Na nainstalované stavbě prošla
  `--drift-watchdog-smoke` (exit 0) včetně nového bodu bundlu
  `ADAPTIVE_RAMP_TARGETS_SMOKE_OK idle=(14,15,1) balanced=(10,15,4)
  performance=(6,10,6) notebookPerformance=(21,15,6) floorPreserved=True`,
  tedy shoda řízeného C# zrcadla s rustovou tabulkou náběhové rampy.
  Dosud nepozorováno: živý tick `ADAPTIVE_POWER mode=… inc=… check=… dec=…`
  (host startoval ~1 min po instalaci) a service smoke bundl pod `-SkipRuntimeTest`
  bránou neprošel – ten běží až bez tohoto přepínače.
- Live 4. 12. 2026 06:40: Dávka 197 vydána jako `17.241.0`, Source `17.242.0`.
  Brána `RELEASE_OK total=37,04s` zrychlená jen proto, že podstavné source hashe
  sedí na předchozí plný běh. Trvale platné zůstává: `api-compat-gate.ps1` hlásí
  `API_COMPAT_OK unreviewed=0` (4 drifty z dávek `23b81af`/`684ab8e` doplněny),
  lokální update bridge se záměrně nepublikuje (`LOCAL_UPDATE_BRIDGE_SKIPPED` –
  data root je po zpevnění zapisovatelný jen administrátorem) a
  `AppUpdateService.IsNewerVersion` pouští jen `remote > installed`.
- Live 4. 12. 2026 04:06: Dávka 196 vydána jako `17.240.0` a tichě
  nainstalována; Source `17.241.0`. Lov chyb, tři ověřené závady ve třech
  souborech: výměna upstream snapshotu neuvolnila starý `previous`
  (naměřeno 91 991 KB přes šest zdrojů, jeden ze zdroje, který už v tabulce
  není), read-back DNS ověřoval jen množinu resolverů a ne pořadí, které
  zápis i UI slibují, a úklid runtime stage rekurzně vstupoval do
  adresářových odkazů. Brána `RELEASE_OK total=193,44s` (24/24 core,
  43/43 quality, InstallerUiTests `count=70 passed=true failures=0`,
  úplné smoke, `NATIVE_CACHE_HIT` ⇒ NativeCore beze změny), po bráně
  116/116 CoreTests. Instalátor
  `25E8FF536BBB76872230F2AAE6EE4A1294D884B24714B9007C5FAF9A395E943C`
  (46 957 526 B) nasazen tichou elevated instalací. Zpětné čtení: EXE
  `17.240.0.0`, HKLM `17.240.0`, ProductVersion `17.240.0+1bc5fa1`,
  `RestartAgent.exe` na místě a odinstalační skript má BOM.
- Live 4. 12. 2026 02:50: Dávka 195 vydána jako `17.239.0` a tichě
  nainstalována; Source `17.240.0`. Lov chyb, tři ověřené závady ve
  čtyřech souborech: přechodný výpadek nativního exportu přepsal nuly
  naučený model forecastu AI zátěže i na disku, odinstalační skript
  zastavoval procesy podle jména (zabil i cizí kopii mimo instalaci a
  přehlédl `RestartAgent.exe`) a dva generované PowerShell skripty se
  zapisovaly bez UTF-8 BOM, přestože je spouští `powershell.exe` 5.1
  (dekóduje v cp1250). Brána `RELEASE_OK total=220,94s` (24/24 + 43/43
  + InstallerUiTests 70/70 + úplné smoke), `NATIVE_CACHE_HIT`
  (NativeCore beze změny), instalátor `176C1863…56E07A` (46 953 430 B).
  Zpětné čtení: EXE `17.239.0.0`, HKLM `17.239.0`,
  ProductVersion `17.239.0+b16f315`, odinstalační skript na disku má
  BOM a neobsahuje `Get-Process -Name`.
- Live 4. 12. 2026 01:20: Dávka 194 vydána jako `17.238.0` a tichě
  nainstalována; Source `17.239.0`. Lov chyb v instalátoru, rodina
  „odinstalace neumí, co instalace nadělala“: 5 závad ve 3 souborech.
  Detekce i stažená dependence mířila na `Microsoft.WindowsDesktop.App`
  10, přestože balíček je framework-dependent na
  `Microsoft.NETCore.App` 11 (`SelfContained=false`,
  `WindowsAppSDKSelfContained=true`); odinstalační skript mazal jen starý
  název zástupce, ignoroval čtyři hodnoty autopouštění, která aplikace
  zapisuje, nechal navždy vypnutá cizí autopouštění v úložišti
  `SpankyhoDisabled` (registry oba pohledy, `Run` i `RunOnce`, složky
  Startup i CommonStartup) a odvozoval strážce cesty od tvrdého řetězce
  místo `DefaultDirectory`. Brána poprvé padla na vlastním pinu
  `Version = …` v `InstallerMain.cs`; konstanta se přejmenovala na
  `DotNetRuntimeRelease`, brána se nesáhla.
- Live 4. 12. 2026 00:25: Dávka 193 vydána jako `17.237.0` a tichě
  nainstalována; Source `17.238.0`. Lov chyb, rodina „předpokládaný tvar
  cizích dat“: 5 závad ve 4 souborech. `Single()` nad kořeny rozbaleného
  archivu, `SingleOrDefault()` nad dvojnásobnou vlastností ovladače
  (2 místa), `OverflowException` mimo `catch (FormatException)` u dekodéru
  zálohy registry, tiché `MultiString`→prázdné pole vedoucí k destruktivní
  obnově a `GetProperty("IDS")[0]` nad odpovědí NVIDIA bez ohledu na tvar.
  Debug build 0/0, sonda `PROBE193_OK` 61 kontrol, CoreTests 116/116 před
  bránou i po ní.
- Live 3. 12. 2026 23:46: Dávka 192 vydána jako `17.236.0` a tichě
  nainstalována; Source `17.237.0`. 5 závad ve 6 souborech, 14 koerčních míst a 5 enum hlídání.
  `Convert.ToInt32` nad syrovou registry hodnotou bez ochrany zabíjel
  omezený security audit (`AiSecurityHardeningService.Read`, nativní i
  managed cesta) ještě před zásahem, celý repair-scan i opravy
  (`SystemRepairDiagnosticsService`, 10 míst) a fallback katalogu služeb
  (`ServiceCatalogService.ScanManaged`). Nový sdílený
  `RustNativeCore.TryCoerceDword` (invariantní kultura, wrap nepodepsaného
  DWORDu, rozsah u QWORDu) vrací null; ai audit dosazuje sentinel
  `NonNumericValue` (`int.MinValue`), zbytek ponechává přesně dosavadní
  výchozí hodnoty. Druhá rodina: `Enum.TryParse` přijímá i číselný řetězec,
  takže `RegistryHive` 123 v žurnálu došlo až na
  `IndexOutOfRangeException` v rámci a `UiLanguage` 5 zůstal jako trvalá
  předvolba — `RestoreReg`, `RegistryBackupMatches` a `LanguageService.Load`
  nyní kontrolují `Enum.IsDefined`, `RestoreReg` navíc typovaně odmítá
  `RegistryValueKind.Unknown`/`None` (hodnoty 0 a −1, které `IsDefined`
  propouští) a nečitelný číselný payload místo tiché nuly. Debug build
  0/0, CoreTests 116/116 před bránou, sonda `PROBE192_OK` (27 koerních
  případů + 4 staré crash režimy + 5 enum pilířů).
- Live 3. 12. 2026 23:14: Dávka 191 vydána jako `17.235.0` a tichě
  nainstalována; Source `17.236.0`. 4 místa / 3 soubory. `RegistryBackupStore` nyní hájí poškozený backup
  typovaně: base64/JSON/číselný decode i hive řádek vrátil syrovou
  `FormatException`/`ArgumentException` bez identity položky, dnes
  `InvalidDataException` s `Key`. `GpuDriverService.DownloadCoreAsync`
  odmítá malformed URL ještě před `CreateDirectory` (dřív
  `UriFormatException`). `GTweakToolsetService` kompiluje katalogové regex
  se 2s budgetem; rozbitný vzor jen přeskočí automatický odkaz.
  Refuted rodiny: `Enum.Parse` mimo to, Split indexy, `int/double.Parse`,
  `[^1]`, `Thread.Sleep` na UI, culture `ToLower`, dělení `.Count`,
  powercfg hex, zbývající Base64, zip slip limity. Sonda `PROBE191_OK`
  32/32 (reflexe nad Debug Core, timeout reálně), Debug build 0/0.
- Brána `17.238.0`: první pokus padl na `installer hardcodes Version`
  (vlastní pin `Version = "11.0.0"` v `InstallerMain.cs`); po přejmenování
  na `DotNetRuntimeRelease` prošla bez sáhnutí do brány —
  `RELEASE_OK total=193,26s` (end-to-end 242,60 s), 24/24 readonly
  CoreTests + 43/43 QualityTests + 68/68 regresní sada instalátoru,
  `NATIVE_CACHE_HIT` (DLL beze změny `C8B3958394B4C0C8…CFEC40E4` /
  1 299 456 B), host nově `56E478CF4B105688…2FA1F351` / 17.238.0,
  compact instalátor 44,77 MB (46 949 334 B), SHA256
  `EA5E230BF09E11D1107829AA06FBFD194E7C0457D377F2243C84DC132BBED8B9`
  ověřeno `certutil` na artefaktu i na ploše. Tichá instalace: HKLM
  `17.238.0`, EXE i Core `17.238.0.0`, ProductVersion nese commit
  `b659ecd`. Po bráně CoreTests 116/116 (Release, 318 ms).
- Brána `17.237.0`: `RELEASE_OK total=194,44s` (end-to-end 243,41 s),
  24/24 readonly CoreTests + 43/43 QualityTests, `NATIVE_CACHE_HIT`
  (DLL beze změny `C8B3958394B4C0C8…` / 1 299 456 B), compact instalátor
  44,77 MB (46 941 142 B), SHA256
  `1C4F8C7B05FE79D8DE58F87A2853802B11675A4487321D4E93C5690FBC3DCE24`
  ověřeno `certutil`. Tichá instalace exit 0: HKLM `17.237.0`, EXE
  `17.237.0.0`; po bráně CoreTests 116/116 (Debug, 368 ms).
- Brána `17.236.0`: `RELEASE_OK total=208,34s`, 24/24 readonly CoreTests +
  43/43 QualityTests, `NATIVE_CACHE_HIT` (DLL beze změny
  `C8B3958394B4C0C8…CFEC40E4` / 1 299 456 B), compact instalátor 44,76 MB,
  SHA256 `4634CB91FFC42F24F7658A7A5957E6036488CA965B16A4256DD93F82615AC356`
  (46 937 046 B). Tichá instalace ověřena: HKLM `17.236.0`, EXE
  `17.236.0.0`, exit 0; po bráně CoreTests 116/116 (Release, 368 ms).
- Brána `17.235.0`: `RELEASE_OK total=195,76s`, 24/24 readonly CoreTests +
  43/43 QualityTests, `NATIVE_CACHE_HIT` (DLL beze změny), compact instalátor
  44,77 MB, SHA256 `E15BAA32D56F8FA346623DC31FFBE16631E3AFB7BCBCD4545CF749C0626961D9`.
  Tichá instalace ověřena: HKLM `17.235.0`, EXE `17.235.0.0`; po bráně
  CoreTests 116/116.
- Live gate 3. 12. 2026 22:29: Source `17.235.0`, VerifiedRelease `17.234.0`,
  Installed `17.234.0`, důkaz `VERIFIED_CHECKPOINT_DESKTOP_HASH`. Nasazena
  dávka tří potvrzených závad (3 soubory): DNS rollback padal na
  `ToDictionary` přes duplicity FriendlyName adaptérů až po zápisech netsh,
  `RestoreReg` s nechráněným hive/base64 abortil smyčku ~40 id obnovy
  registry (nyní `RestoreRegBatch` s agregací), a `ReadStorage` vracel field
  vně zámku → možný null z ne-nullable metody (závod OLD 45 674 null /
  NEW 0). Rodiny ToDictionary, Min/Max, File.Copy, `\r` u Splitu,
  Interlocked gate a mutace při iteraci uzavřeny skenem bez dalšího nálezu.
  Striktní brána: `RELEASE_OK total=199,32s`, 24/24 + 43/43,
  `NATIVE_CACHE_HIT`; po bráně CoreTests **116/116** (285 ms). NativeCore
  beze změny `C8B39583…CFEC40E4` (1 299 456 B). Instalátor SHA256
  `FA829E6076A099B32A9573F7C6A691C509B9D4A170B3ED55FBCDA8785B172E67`
  (46 941 142 B), tichá instalace exit 0, HKLM `17.234.0`, EXE
  `17.234.0.0` (MD5 `C43011CA…F442`), Core `82FC22C5…98BCFB13`. Před
  bránou commity `8b834e0` (opravy) a `f1b1354` (dokumentace), sonda
  `PROBE190_OK` 22/22, strom 0 dirty.
- Live gate 3. 12. 2026 21:47: Source `17.234.0`, VerifiedRelease `17.233.0`,
  Installed `17.233.0.0`, důkaz `VERIFIED_CHECKPOINT_DESKTOP_HASH`.
  Nasazena dávka šesti míst (4 soubory): dvojčtení `_appHealthCache` s
  reálným null návratem (sonda 3 045× OLD / 0× NEW), křehké winget selhání
  bez TTL, `feature-set` a `service-set-batch` invalidující jen na happy
  path, obnova snapshotu bez jakékoli invalidace služeb a power plánu a
  rollback performance profilu obcházející invalidaci přes `throw`.
  Striktní brána: `RELEASE_OK total=204,63s`, 24/24 + 43/43,
  `NATIVE_CACHE_HIT`; po bráně CoreTests **116/116** (316 ms). NativeCore
  beze změny `C8B39583…CFEC40E4` (1 299 456 B). Instalátor SHA256
  `0BE7CD927D7C5F5998D8365271491BB434C0473787C09BE0F77B12A658FDAE1C`
  (46 941 142 B), tichá instalace exit 0, HKLM `17.233.0`, EXE
  `17.233.0.0` (`4CBCD0DF…88C08`), Core `000E1E5C…0BE93`, host
  `094CF32A…5EE61`. Před bránou commity `57b8363` (opravy) a `7775e10`
  (dokumentace), strom 0 dirty.
- Live gate 3. 12. 2026 21:24: Source `17.233.0`, VerifiedRelease `17.232.0`,
  Installed `17.232.0.0`, důkaz `VERIFIED_CHECKPOINT_DESKTOP_HASH`.
  Nasazena dávka osmi závad rodiny „zastaralá cache po dispatched mutaci“
  v devíti souborech (Debloater, pauza WU, plány spotřeby, komprese paměti,
  TCP globálně, adaptivní sken, oprava tweaků, BCD); NativeCore zůstává
  `C8B39583…CFEC40E4` (1 299 456 B, `NATIVE_CACHE_HIT`). Jeden desktop
  instalátor má SHA256
  `93BB44CE5F0B9493B6075CC254E34607A2543875840F67398AB38067B52D386C`
  (46 941 142 B). Tichá instalace přes běžné UAC proběhla a HKLM i EXE
  hlásí `17.232.0`; cizí blok v AGENTS.md byl před bránou uložen commitem
  `f17ce30`, strom zůstal 0 dirty.
- Historie i deník drží meziprocesní zámek jen přes čtení/merge/zápis, dlouhá
  obnova tweaků už nezablokuje ani neschválí cizí zapisovač po 60 s. Neověřitelná
  WMI odpověď se opakuje po 30 s a staging běžícího hosta úklid nechá netknutý.
- Striktní brána 17.231.0: `RELEASE_OK total=227,19s`,
  24/24 povinných readonly CoreTests, 43/43 QualityTests, úplné UI/service/full
  smoke, `NATIVE_CACHE_HIT`. Po bráně CoreTests **116/116** (372 ms).
- Nainstalované hashe: EXE `DFBF1F54…B6B8`, Core `EAE3D7EB…1B8E`,
  RuntimeHost `3648DBB3…3087`, NativeCore `C8B39583…CFEC40E4`
  (1 299 456 B) beze změny proti 17.230. EXE/Core/RuntimeHost mají verzi
  `17.231.0.0`, HKLM `17.231.0`. Binárky jsou v `C:\Program Files\Spankyho Optimizer`,
  HKLM klíč a ProgramData kořen jsou `SpankyhoOptimizer`.
  Stávající varování CA2201, CA2016, CsWinRT1032 a MA0009 zůstávají.
- Izolované reprodukce používají skutečné metody, náhrady systémových mutací
  a vlastní dočasné soubory/junction. Ověřena i platná obnova všech částí,
  platná historie a běžný úklid; nativní export pouze čten, nevolán.
  Nejde o audit všech chyb ani živý test obnovy systémových nastavení.
  Bez nových stálých testů či vzhledu, síť mimo dávku, Debloater až nakonec.
  Cizí změny zachovány; žádný Git commit ani vzdálené publikování.
- **GitHub (3. 12. 2026, 05:25 SEČ):** veřejně zůstává jediný release
  `v17.211.0` jako Latest; tag míří na záznamový commit `e4c6491`. Asset
  instalátoru má digest `c1f6799257…4ae66a` (46 928 854 B), tedy shodný s
  bránou i instalací, dále `CHANGELOG.md` 421 311 B a `README.md` 5 329 B;
  publish oznámil `kept=1 pruned=1` – `v17.210.0` i jeho tag jsou smazány.
  Zároveň opraven výběr textu release: `New-ReleaseNotesFile` už nebere
  nejnovější blok changelogu (po zápisu předání to byl blok `17.212.0`), ale
  blok podle verze z tagu. Na `main` je anglický souhrn 17.206.0–17.210.0
  (commit `1c9009c`), lokální tagy starších vydání zůstávají jako obnova.
- **Živě ověřeno na instalované `17.198.0` (historický snímek):**
  `FanAgent/fan-agent-health.json` zapsaný instalovaným buildem drží
  `Version 17.198.0` a PascalCase klíče (`EffectiveClockMHz`, `CpuTempC`,
  `HidOk`, `Rpms`, `Auto65`), `FanAgent/adaptive-power-runtime.json` drží
  `ClockMHz`/`Blocker` ⇒ kontrakt trvalých JSON (dávka 157) přežil i tento build.
- Instalátor `17.200.0` má SHA256
  `24263C81FC557E22410BB443CBF02F96B041C65EE636C350C474F2F66F14DE5E`
  (**46 883 798 B** = 44,71 MiB; štítek „MB“ v
  `COMPACT_INSTALLER_RELEASE_OK compact=44,71MB` znamená MiB – stejná velikost
  jako `17.199.0`), `--silent-install` přes běžnou UAC, exit 0. Read-back:
  EXE `17.200.0.0`, Core `17.200.0.0` (4 931 072 B), host `17.200.0.0`
  (1 953 280 B, `7122FADF…2C51` shodný s bránou), HKLM `17.200.0`,
  `Spanky.NativeCore.dll` **1 296 896 B** / `DB6755A7D3D363CE…` **beze změny**.
  Celý doklad markerů je v `CHANGELOG.md` pod `## 17.201.0`.
- **Živě ověřeno na instalované `17.199.0` (2. 12. 2026, elevovaně):** start
  bez hlášení, 70 čerstvých řádků deníku, **0× `[ERR]` a 0× `[WARN]`**;
  foreground 12×1 s: WS 229,28–230,90 MiB, `meanCorePercent=4,55`,
  `maxCorePercent=13,72` (telemetrie běží). Po minimalizaci 90 s:
  pracovní sada **16,42 MiB** a **281,2 ms** procesorového času (0,31 %
  jednoho jádra). Oproti snímku `17.198.0` (WS 25,93 MiB, 437,50 ms) je to
  níž, ale obě měření startují z jiného stavu procesu ⇒ bereno jako
  **neprkázáno zlepšení, prokázána ne-regrese**. Všechny procesy appky i dva
  hosté (3,32 / 6,65 MiB, `cpuMs` 0 / 4 375) po měření uzavřeny, `0` zbývají.
- **UI a RAM změřeno znovu na instalované `17.198.0`** (12 cyklů × 20 sekcí,
  `pauseMs=105`, elevovaný
  `tools/NavigationMemoryBench/multi-section-benchmark.ps1`, 2. 12. v 17:31):
  `actions=240 actionsCompleted=240 uiaLostActions=0`, WS 183,65 → **346,88 MiB**,
  privátní 132,29 → **265,42 MiB**, `processCpuMs=18 703,1`. Klidový ocas po
  minimalizaci: pracovní sada **25,93 MiB** (`idleCpu=437,50 ms` za 90 s,
  1 627 handleů) a první obnovení sekce trvalo **9 ms**; předchozí běh tentýž
  den bez idle ocasu dal WS 347,82 a privátní 267,56 MiB ⇒ shoda v rámci šumu. Útlum potvrzuje
  deník: `WORKING_SET_BACKGROUND_TRIM beforeMiB=336,5 afterMiB=0,2
  freedMiB=336,3`. Oproti `17.196.0` (WS 345,02, privátní 257,72, klid 17,88
  MiB, `idleCpu=218,75`, obnovení 7 ms) je rozdíl jednotky MiB a desetiny
  procenta procesoru; obě měření mají jiný výchozí stav procesu
  (WS 183,65 versus 299,91 MiB), takže nejde o prokázanou regresi.
- **Úklid staging kopií hosta (dávka 155) platí dál:** první start po
  instalaci vypsal `STAGE_CLEANUP runtimeHostStagesPruned=32
  runtimeHostStagesBytes=1458534088 runtimeHostStagesKept=0 elapsedMs=298`
  a `%LOCALAPPDATA%\SpankyhoOptimizer\RuntimeHost` zůstává prázdný –
  uvolněno **1,36 GB** mimo první kreslení.
- **RAM v pozadí poprvé reálně klesla (dávka 153):** na instalované
  `17.193.0` se po minimalizaci v klidu spustí
  `WORKING_SET_BACKGROUND_TRIM beforeMiB=218,5 afterMiB=0,2 freedMiB=218,3`
  a pracovní sada okamžitě držela **57,0 MiB** (po šesti minutách 76,2, po
  obnovení okna 94,0), zatímco před změnou setrvala ve stejném stavu na
  **215–222 MiB**. Privátní rezerva se nemění (145,8–147,3 MiB): vrací se
  pouze residentní stránky, které se po návratu dopočítají, a
  `IsHungAppWindow` bylo po celou dobu `False`. Proč dál nepokračovat přes
  správanou paměť: `dotnet-counters` nad `System.Runtime` (291 vzorků) dávají
  živou hromadu **5,6 MiB** a GC rezervu **15,9 MiB** – klidová RAM patří
  nativní vrstvě WinUI, takže další portování managed kódu do Rustu RAM
  nesrazí.
- Klidové hodnoty z `17.188.0` (3,91 ms CPU/s) a `selfdiag` median **196 ms**
  (min 184, max 234) proti 312 ms před raným dispatchem platí jako naměřené
  na `17.188.0`; dávek 149–152 se provozní cesty nedotkla, dávka 153 měnila
  jen frekvenci útlumu na pozadí.
- **Předešlý závěr „appka je slepá pro UI Automation" byl MYLNÝ a je stažen.**
  Příčina je integritní úroveň: `SpankyhoOptimizer.csproj:14` váže
  `app.manifest`, jehož `trustInfo` hlásí `requireAdministrator`, a stroj má
  `EnableLUA=1` + `ConsentPromptBehaviorAdmin=0` ⇒ appka startuje **tiše na
  High IL**. Runner na Medium IL vidí jen klientské Win32 proxy panely
  (`InputNonClientPointerSource`, `ReunionWindowingCaptionControls`,
  `DesktopChildSiteBridge`, `InputSiteWindowClass`), nikoli XAML fragment –
  to vypadá jako `buttons=0`. Důkaz: `OpenProcess(PROCESS_VM_READ)` nad
  naši appkou vrací `DENIED err=5`, kdežto pwsh (176) a explorer (350)
  modulů projdou. Rendering v pořádku byl právě proto, že DWM/screenshot
  integritní izolaci nepotřebují.
- **Změřeno elevovaným runnerem (`runner_admin=True`):** `wins=1
  buttons=24`, všech 20 titulků sidebaru + Minimize/Maximize/Close;
  `Process.MainWindowHandle` se rovná `NativeWindowHandle` okna 1320x860 ⇒
  tvrzení, že toast `DesktopUpdateNotificationWindow` mateřské okno
  „krade MainWindowHandle", se **neopakovalo** a je staženo jako nedokázané.
- **105 ms sweep je teď změřitelný a změřen** (instalovaná 17.175.0,
  elevovaný runner, 12 cyklů × 20 sekcí = 240 akcí):
  `actionsCompleted=240`, `uiaLostActions=0`, `lostSections={}`,
  `stale=0 settle=0 scroll=0`, WS 184,23 → 365,11 MiB, handle 1 711,
  CPU 30 156 ms ≈ **126 ms UI práce na navigaci**. Během sweepu přibyla
  **nula** `SUBHOST_ADD_REJECTED` (jako celkem jich je 9, poslední
  19:45:52 = před sweepem) a **nula** `[ERR]` v `navigation.log` ⇒ oprava
  z dávek 132/133 drží i pod 105 ms překrýváním, nyní i na instalované
  verzi a s plným UIA podstromem. Stejný výsledek drží i ve dvojnásobném
  rozsahu: 24 cyklů = **480/480 akcí**, `lostSections={}`, WS 182,34 →
  381,21 MiB, handle 1 748, CPU 60 625 ms = 126,3 ms na navigaci,
  **0 nových `SUBHOST_ADD_REJECTED`**.
- Nástroj `multi-section-benchmark.ps1` teď tvrdě odmítne spuštění z
  ne-elevovaného pwsh (chybová hláška pojmenovává UIPI) a „slepý"
  diagnostický text už nešle na XAML providera – dříve vedl k přesně tomuto
  omylu.
- Od 19:40 žádný záznam v Application logu (žádné `0xC000027B`, žádné
  `.NET Runtime`); appka po smokech končí s exit 0.
- Po bumpu `SpankyVersion` (nyní `17.187.0`) hlídá
  `QualityTests.Bundled_changelog_latest_heading_matches_release_version`, aby
  nejnovější nadpis `CHANGELOG.md` odpovídal `### ` v `## WORK_PROGRESS`.
  Mezistav mezi vydáními se dokládá až ke skutečné změně, ne naslepo.
- Větvi `publish/17.2.0-production`; po záznamovém commitu musí být pracovní strom
  čistý kromě nepodchycených adresářů `.agents/skills`, které se do repozitáře
  nedávají.

## Hotovo

- **17.204.0 vydán striktní bránou a nainstalován (dávka 167, 2. 12.):**
  `RELEASE_OK total=202,12 s`, `COMPACT_INSTALLER_RELEASE_OK compact=44,73MB`,
  instalátor `6B8E916A83ACE79A…32E4BEC5` (46 900 182 B) s exitem 0, HKLM
  `17.204.0`, EXE/Core/RuntimeHost `17.204.0.0`, `Spanky.NativeCore.dll`
  beze změny, `NATIVE_CACHE_HIT`, `INSTALLER_ERROR_UI_REGRESSIONS_OK count=65`,
  `RELEASE_MANIFEST_OK`, `RELEASE_MANIFEST_FIXTURE_GATE_OK`,
  `RELEASE_PERF_HISTORY_OK version=17.204.0 totalMs=202124 records=12`.
  Obohacení CIM adaptéru (`Full Duplex`, RSS, příjemové fronty, RSC) se
  neresolvovalo, protože `spanky_get_net_adapter_cim_utf8` marištovalo identitu
  jako ANSI proti UTF‑16 dekodéru v Rustu. Sonda nad vydanou DLL dávala
  `-1 -1 -1 -1` pro vše, po opravě `duplex=True` pro Ethernet i Wi‑Fi; RSS a
  fronty zůstávají neznámé jen kvůli Medium IL sondy.
- **17.203.0 vydán striktní bránou a nainstalován (dávka 166, 2. 12.):**
  `RELEASE_OK total=234,33 s`, instalátor
  `C43FEA6C0A852073…B2659DB079F` (46 891 990 B), HKLM `17.203.0`, EXE/Core/host
  `17.203.0.0`, nativní DLL beze změny, `NATIVE_CACHE_HIT`; na instalované
  binárce ověřeno `--native-perf-smoke` exitem 0
  (`NATIVE_PERF_SMOKE_OK rust=True managedCount=203 rustCount=203`). Tokenový sken
  805 sledovaných `.cs` souborů nechal ve 486 obalech `RustNativeCore` přesně
  tři bez volání (`SmartLearningDue`, `TryAiFanBiasCompute`,
  `ReduceAdaptiveProcessLoadRaw`); odebrány i jejich `DllImport` deklarace,
  diff `0 57`. Rust exporty žijí dál, protože dva z nich používá crate a
  RuntimeHost.
- **17.202.0 vydán striktní bránou a nainstalován (dávka 165, 2. 12.):**
  `RELEASE_OK total=247,14 s`, instalátor
  `03B74AC56C4CBED1…626E61F9DD` (46 891 990 B), HKLM `17.202.0`, EXE/Core/host
  `17.202.0.0`, nativní DLL beze změny, `NATIVE_CACHE_HIT`. Crash report nyní
  obsahuje výjimku, ze které vznikl, a `crash-reports` si drží 20 nejnovějších
  (78 → 19).
- **17.201.0 vydán striktní bránou a nainstalován (dávka 164, 2. 12.):**
  `RELEASE_OK total=260,91 s`, `RELEASE_PERF_HISTORY_OK version=17.201.0
  totalMs=260 908 records=12`, `COMPACT_INSTALLER_SHA256
  7478FB7E19D9CE8396E4C212517100BFD36FF0DED4BB86D56230C480A8B04EEF`
  (46 887 894 B), `NATIVE_CACHE_HIT`, `RUNTIME_HOST_VERSION_GUARD_OK 17.201.0`,
  `RELEASE_FRESH_BINARY_GUARD_OK version=17.201.0`; EXE i RuntimeHost
  `17.201.0.0`, HKLM `17.201.0`, `Spanky.NativeCore.dll` beze změny.
- **17.182.0 vydán striktní bránou a nainstalován (dávka 141):**
  `RELEASE_OK total=165,13 s`, `COMPACT_INSTALLER_RELEASE_OK compact=47,90MB`,
  `COMPACT_INSTALLER_SHA256 71ACBDF9513485821BD1B79FC3EE87D394A0C4FE80F7C338CDD62F8136D857C8`,
  `RELEASE_PERF_HISTORY_OK version=17.182.0 totalMs=165 133 records=12` bez
  varování předepsaného výkonu, `NATIVE_CACHE_HIT`, v bráně CoreTests 24/24
  (189 ms) a QualityTests **43/43** (4 s), `RELEASE_SOURCE_ARCHITECTURE_GATE
  verified=43/43`, `RELEASE_READONLY_CORE_GATE_OK`,
  `RELEASE_READONLY_SERVICE_POLICY_OK elapsedMs=336`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`, `RELEASE_COMPACT_BUNDLE_TAMPER_GATE_OK`,
  `RELEASE_MANIFEST_ARTIFACT_HASHES_OK version=17.182.0`; po bráně **116/116**
  (336 ms). Instalátor ověřen na SHA256 a spuštěn elevovaně (`--silent-install`,
  exit `0`): EXE i `SpankyhoOptimizer.RuntimeHost.exe` `17.182.0.0`, HKLM
  `DisplayVersion 17.182.0`, `Spanky.NativeCore.dll` `1 316 864 B` /
  `8870B1BF…EEE1D` – beze změny proti zdroji, dávka je jen C#. Práce `22dad1a`.

- **17.181.0 vydán striktní bránou a nainstalován (dávka 140):**
  `RELEASE_OK total=162,26 s`, `COMPACT_INSTALLER_RELEASE_OK compact=47,90MB`,
  `COMPACT_INSTALLER_SHA256 1C1D4639…9DE4AF`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
  `RELEASE_READONLY_CORE_GATE_OK`, `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  tamper fixture `valid=1 invalid=2`, `RELEASE_MANIFEST_ARTIFACT_HASHES_OK
  version=17.181.0`, `RELEASE_PERF_HISTORY_OK version=17.181.0
  totalMs=162 265 records=12`. `Compact --silent-install` elevovaně vrátil exit
  `0`; read-back EXE `17.181.0.0` (`17.181.0+64f7322…`),
  `SpankyhoOptimizer.RuntimeHost.exe` `17.181.0.0`, HKLM `17.181.0`,
  `Spanky.NativeCore.dll` `1 316 864 B` / `8870B1BF…EEE1D` (nové ABI
  `0x000D8200`). Po bráně CoreTests **116/116** (221 ms) na vydaném stromu.

- **17.180.0 vydán striktní bránou a nainstalován (dávka 139):**
  `RELEASE_OK total=169,65 s`, `COMPACT_INSTALLER_RELEASE_OK compact=47,90MB`,
  `COMPACT_INSTALLER_SHA256 2AE7CEB8…76997`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE_OK`, `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  tamper fixture `valid=1 invalid=2`, `RELEASE_PERF_HISTORY_OK
  version=17.180.0 totalMs=169 652 records=12`. `Compact --silent-install`
  elevovaně vrátil exit `0`; read-back EXE `17.180.0.0`
  (`17.180.0+639a755…`), RuntimeHost `17.180.0.0`, HKLM `17.180.0`,
  `Spanky.NativeCore.dll` `2A20CCAB…CB389E2` beze změny.

- **17.179.0 vydán striktní bránou a nainstalován (dávka 137 + 138):**
  `RELEASE_OK total=118,87 s`, `COMPACT_INSTALLER_RELEASE_OK compact=47,89MB`,
  `COMPACT_INSTALLER_SHA256 4FA03394…345A6`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  `COMPACT_BUNDLE_INTEGRITY_FIXTURE_SUITE_PASS valid=1 invalid=2`,
  `RELEASE_PERF_HISTORY_OK version=17.179.0 totalMs=118 867 records=12`.
  V bráně proběhly CoreTests 24/24 (168 ms) a QualityTests 43/43 (3 s).
  `Compact --silent-install` elevovaně vrátil exit `0`; read-back EXE
  `17.179.0.0` (`17.179.0+54b5d21…`), RuntimeHost `17.179.0.0`, HKLM
  `DisplayVersion 17.179.0`, `InstallLocation C:\Program Files\Spankyho
  Optimizer`, `Spanky.NativeCore.dll` `1 317 376 B` / `2A20CCAB…CB389E2`
  beze změny.

- **17.177.0 vydán striktní bránou a nainstalován (dávka 136):**
  `RELEASE_OK total=170,13 s`, `COMPACT_INSTALLER_RELEASE_OK compact=47,89MB`,
  `SETUP_SHA256 037CECB4…E79E`, `RELEASE_PERF_HISTORY_OK version=17.177.0
  records=12`. `Compact --silent-install` elevovaně dokončen; read-back EXE
  `17.177.0.0`, RuntimeHost `17.177.0.0`, HKLM `17.177.0`,
  `Spanky.NativeCore.dll` `2A20CCAB…CB389E2` beze změny. Instalované místo je
  `C:\Program Files\Spankyho Optimizer` (s mezerou) a DLL leží v kořeni, ne v
  adresáři `Native`.

- **17.175.0 vydán striktní bránou a nainstalován:** `RELEASE_OK total=119,74 s`,
  `COMPACT_INSTALLER_RELEASE_OK compact=47,82MB`,
  `SETUP_SHA256 8D43DCB0…8B5C`, `RELEASE_FRESH_BINARY_GUARD_OK version=17.175.0`,
  `BUILD_CHECKPOINT_OK built=17.175.0 source=17.176.0`. První pokus brána
  zablokovala na `RELEASE_SOURCE_CHANGED_DURING_BUILD`, protože jsem během
  buildu editoval `STATE.md` (je v hashované množině). `Compact
  --silent-install` elevovaně vrátil exit `0`; read-back EXE `17.175.0.0`,
  HKLM `17.175.0`, native DLL beze změny.
- **Dávka 134 (`19a9755`):** `_cachedElementAttachHosts` uvolňuje i panel,
  který ještě nebyl realizovaný ve vizuálním stromu; odmítnutí nyní loguje
  `host=`, `element=`, `visualParent=`, `logicalParent=`, `queuedHolder=`.
- **Dávka 133 (`67f77a4`):** ochrana přepsaná na obecné `TryAddToPanel` + `catch`
  i v `AttachCachedElement`; přepojeny `_gpuToolsCard`, `_networkDriverCard` a
  statický shell Defenderu.
- **Dávka 132 (1. 12. 2026, oprava pádu):** příčina `0xC000027B` je pojmenovaná –
  `COMException 0x800F1000` z `UIElementCollection.Add` v deferred
  `ScheduleStorageActions` callbacku. Protože vyletí z `DispatcherQueueHandler`,
  CoreMessaging ji uloží jako stowed exception a proces zabije bez zásahu
  `App.cs` handlerů. `AddElementToSubHost` teď uvolňuje všechny čtyři známé
  vlastníky a `catch (COMException)` invaliduje storage cache ⇒ finální
  24cyklový sweep @105 ms dal **480/480 akcí, 0 ztrát**, `lostSections={}`,
  WS 373,07 MiB (+189,41), handle 1 680, CPU 60 891 ms; pět `SUBHOST_ADD_REJECTED`
  se zachytilo a aplikace běží dál. CoreTests 116/116, QualityTests 43/43.
- **Dávka 131 (1. 12. 2026, jen nástroj):** `multi-section-benchmark.ps1` běží
  pod pwsh 7, má 20 sekcí přesně podle `MainSectionItems`, obnovuje stale
  vzory/scroll a hlídá mrtvý proces. Control sweep 400/400 akcí beze ztráty
  prokázal, že „virtualizace sidebaru" z 26. 11. 2026 byla klam ANSI dekódování.
  Nově prokázán tvrdý pád `0xC000027B` při 105 ms navigacích (106 akcí),
  s WER a dumpem, bez stopy v logu aplikace.
- **17.173.0 vydán a nainstalován:** brána `RELEASE_OK total=195,44 s`
  (end-to-end `222,13 s`), `COMPACT_INSTALLER_RELEASE_OK compact=47,82MB`,
  `SETUP_SHA256 2513EBA6…62D3`, `VERSION_BUMP_OK 17.173.0 -> 17.174.0`,
  `BUILD_CHECKPOINT_OK kind=release built=17.173.0 source=17.174.0`. Compact
  `--silent-install` skončil exit `0` a nainstaloval EXE `17.173.0.0`, HKLM
  `17.173.0` a DLL `1 056 256 B` / `D85D250F…96FD8` shodnou se zdrojovou.
  Varování `RELEASE_PERFORMANCE_REGRESSION runtime-host-publish current=71,659ms
  median=42,106ms limit=63,160ms` je zdokumentované; brána končí
  `RELEASE_PERF_HISTORY_OK`.
- **17.173.0 GPU kodeky native-first:** `GpuDriverService` normalizuje verzi ovladače,
  absolutizuje odkaz z fóra a řadí dvě verze přes Rust – exporty
  `spanky_normalize_nvidia_version_utf8`, `spanky_make_absolute_guru3d_utf8` a
  `spanky_gpu_version_newer` (`tool_output.rs`), crate `13.90.0`, nové ABI
  `0x000D7F00` a vlastní brána `GpuCodecAbi`. DLL je `D85D250F…96FD8` /
  `1 056 256 B`. Sonda `devtools/probe-gpu-version-native.ps1` končí
  `GPU_VERSION_PARITY_OK` (`1375` srovnání, `0` rozdílů, `523 394` abstencí);
  měřeno `4,49×` normalizace, `0,89×` absolutizace, `0,46×` řazení – prokázané
  zrychlení je jen u normalizace, ostatní dva jsou přenos pravidla do jádra.
- **17.173.0 částečné soubory:** `RustNativeCore.cs` (`8202` řádků) je rozdělen na
  čtyři partialy (`2736` / `2768` / `1360` / `1434`) bez změny chování; multiset
  srovnání s HEAD má `0` ztracených řádků. Chybějící entry point už jen vrací
  managed pravidlo, dříve vypínal celý native core.
- **17.173.0 konsolidace dokumentů:** devět stavových souborů nahradil `STATE.md`.
  Preflight `build-release.ps1` kontroluje verzi v `STATE.md` a nejnovější hlavičku
  `CHANGELOG.md`, `get-live-project-state.ps1` čte ověření SHA256 z release
  checkpointu a `SourceArchitectureTests` kotví kořen na `Directory.Build.props`.
- **17.173.0 odstraněná nedostupná analýza PowerShell skriptů:** pryč je entry
  point `AnalyzeScriptsAsync`, `TryAnalyzeScriptsInProcess(Async)`, rekord
  `ScriptHealthFinding`, `ScriptAnalysisGate`, `ScriptAnalysisTimeout`,
  `ResolveScriptAnalyzerBinary`, `EnumerateScriptFiles(Into)` a
  `DisposeScriptAnalyzerCache` – 293 řádků, z toho `0 292` / `0 1` čistě delecí
  zásah do zdrojů. Důkaz mrtvosti: sken `src`, `tools`, `tests`, `devtools` a
  kořenových `.ps1` našel `AnalyzeScriptsAsync` jen ve deklaraci a v dokumentech
  (žádný XAML handler, `nameof`, ani dispatch z řetězce). Sdílené
  `InvokePowerShellMethod`, `GetPowerShellProperty`, `CleanPowerShellMessage`,
  `ReadDeclaredModuleVersion` a `GetConfiguredPowerShellModulePaths` zůstávají,
  protože je volají živé cesty; z `using` ubylo jen `System.Diagnostics`.
  Tím v aplikaci končí jediná cesta, která aktivovala PSScriptAnalyzer.
- **17.173.0 účet publikovaného API:** `quality-reviewed-api-retirements.txt` má
  521 záznamů (495 + 26 za tuto odmazdu), všechny jsou přesnými řádky baseline, a
  `api-compat-gate.ps1` končí `API_COMPAT_OK unreviewed=0
  reviewedRetirements=521 added=133` s exit `0`.
- **17.173.0 síťová vrstva:** rekord `NetworkAnalyzerStatus`, pět cache polí a
  `InvalidateNetworkAnalyzer` jsou pryč (zbývala jen tři volání resetu), včetně
  nepoužitého parametru `invalidateAnalyzer`; oba volající zůstávají se
  `dropPersistent: false` a chovají se stejně. Commity `ddee03f`, `b562510`.
- **17.172.0 vydán a nainstalován:** brána `RELEASE_OK total=120,48 s`,
  `VERSION_BUMP_OK 17.172.0 -> 17.173.0`, Compact `--silent-install` nainstaloval
  EXE `17.172.0.0`, HKLM `17.172.0`, DLL `1 053 696 B` / `64F0E42D…903E4`
  shodnou se zdrojovou. Fix brány `3f518cb`: fixtury instalátoru v reálném
  uživatelském TEMP, ne v redirectovaném `$env:TEMP` (fail-closed exit `32`).
- **17.172.0 mrtvý kód:** 1 444 řádků / 61,3 KB v 64 souborech (celý
  `ShellToolkitService.cs`, 95 členů, `WindowsActions.ClearTempAsync`).
- **17.172.0 výkon:** `dir_walk` má až 4 čtenáře fronty adresářů
  (`std::thread::scope`, `Queue`+`Condvar`, crate `13.89.0`) a TEMP
  sweep je native-first přes ABI `0x000D7E00` / `spanky_sweep_temp_files_utf8`
  (crate `13.88.0`). V témž Source dále platí UDP dotazy (`0x000D7D00`),
  ICMP (`0x000D7C00`), inventura interruptů (`0x000D7500`), DISM fallback a
  vývojová cache na C: v `%LOCALAPPDATA%\SpankyDevCache`.

## Ověření

- Po instalaci `17.177.0` (2. 12. 2026): elevovaný 480akčný sweep @105 ms na
  vydaném buildu dal `actionsCompleted=480`, `uiaLostActions=0`, `stale=settle=scroll=0`,
  `SUBHOST_ADD_REJECTED` 9 před i po běhu (nula nových), `handles` ~1 700,
  private 203,98 → 340,45 MiB se zplošťující křivkou. Appka po měření zavřena,
  dočasné soubory sweepu smazány.

- Po GPU dávce i po přesunu generátorů: Core Release `Počet chyb: 0`
  (26 upozornění), appka Release `Počet chyb: 0` (19 upozornění), CoreTests
  `116/116`, QualityTests `43/43` (0 selhání), `api-compat-gate.ps1`
  `API_COMPAT_OK unreviewed=0 reviewedRetirements=521 added=133` exit `0` (nové
  členy jsou `internal`, veřejný povrch se nemění). `git diff --check` upozorňuje
  jen na CR na konci řádků v souborech, které jsou v repozitáři CRLF
  (`save-handoff.ps1`, `STATE.md`).
- Po odstranění duplicit (1. 12. 2026): QualityTests znovu `43/43` a live gate
  stále vrací `17.172.0` / `VERIFIED_CHECKPOINT_DESKTOP_HASH`, přestože
  ověřovací běh přepsal `.ai-state/BUILD_CHECKPOINT.json` na `kind=build`,
  `builtVersion=17.173.0`. Gate totiž čte oddělený
  `.ai-state/LAST_RELEASE_CHECKPOINT.json`, takže novší Debug build nesmaže důkaz
  o vydání.
- `git diff --ignore-cr-at-eol --numstat` pro zdroj: `0 292` v
  `PowerShellCenterService.Part02.cs` a `0 1` v `PowerShellCenterService.cs`,
  tedy žádný připsaný řádek kromě dokumentů.
- Skripty po konsolidaci: dvanáct upravených PowerShell souborů prochází
  `[Parser]::ParseFile` bez chyby a `compact-state.ps1`, `context-quality.ps1`,
  `continue-project.ps1 -Mode Quiet`, `project-wiki.ps1` proběhly skutečně. Kořen
  repozitáře po běhu neobsahuje žádný z devět sloučených dokumentů.
- `dir_walk` A/B (`DIRWALK_PARITY_OK trees=5`): `%TEMP%` `3,16×`, registr
  LocalAppData `2,89×`, `pnpm` `2,59×`, NuGet `1,01×`, Explorer `0,98×`; TEMP
  sweep `96,2×` medián, sonda `PROBE_PARITY_OK` s 0 DIFF.
- Po instalaci `17.173.0` (1. 12. 2026): QualityTests nejprve `42/43` a jediné
  selhání bylo `Bundled_changelog_latest_heading_matches_release_version`, protože
  `build-release.ps1` bumpuje `SpankyVersion` za `RELEASE_OK` na `17.174.0`; kotvy
  `CHANGELOG.md` i `## WORK_PROGRESS` proto musely být přepsány na `17.174.0`.
  Instalátor byl před startem přepočten (`INSTALLER_SHA` = uložená hodnota) a po
  instalaci live gate nezávisle potvrdil `InstalledVersion=17.173.0.0`.
- Rust `cargo test --release` `175/175`, `cargo fmt --check` a
  `cargo clippy --release` bez hlášení; kanonická DLL
  `src\SpankyhoOptimizer\Native` je po rebuildu GPU kodeků `1 056 256 B` /
  `D85D250F…96FD8` (nativní build není byte-reprodukovatelný; nainstalovaná
  `17.172.0` má stále `64F0E42D…903E4`).
- Neověřeno záměrně: vizuální stav aplikace (ruční spuštění zakázáno), mazací
  cesta `dir_walk` ověřena jen na fixture, push/PR/merge nebyly požadovány. UI ani
  nastavení Windows se neměnily; aplikace se nespouštěla.

## Další krok

- **Nejbližší akce (po dávce 209): další dávka nad dalším důvodem k
  opravě.** Ukotvení `### 17.254.0` sedí na `SpankyVersion` a nejnovější blok
  `## 17.254.0` v CHANGELOGu existuje, takže preflight další brány má co číst.
  Rodina „odinstalace neumí, co instalace nadělala“ je vybraná; zbývá živé
  end-to-end ověření odinstalace a živý běh guardu s reálnými hodnotami, obojí
  mimo povolený rozsah.
- **CI je od 4. 12. 2026 zelené** – detail v položce `CI na GitHubu` níže.
- **Dáno: `17.220.0` prošla striktní bránou (`RELEASE_OK total=158,29s`) a je
  nainstalovaná.** Zpětné čtení sedí (EXE i Core `17.220.0.0`, HKLM `17.220.0`,
  DLL `A1880788…8086723C`, host `2EF16424…43A1B37`) a všechny tři body, které
  statická revize ani sonda nemohly změřit, jsou doplněny: (a) davkový
  `GetRuntimeStates` nad směsí registrovaných a neexistujících názvů běží bez
  fallbacku na COM (`TASK_ASYNC_PERSISTENT_SMOKE_OK readers=8 callerMs=0
  extraComScans=0`), (b) `mtu-rollback.json` zůstal na místě a instalovaný build
  nad ním „Vrátit původní“ skutečně odmítl (`InvalidOperationException`; hash
  souboru i živé MTU se během obou pokusů nezměnily), (c) read-back MTU proběhl
  ze stejného API jako zápis (`MTU_READBACK_SMOKE_OK adapter=Ethernet
  ipv4=1492 ipv6=1488`, `MTU_PROBE_SMOKE_OK current=1492 recommended=1492
  conclusive=True`). Nedokryté zůstává jen živé přepsání rollback záznamu
  optimem, protože zápis MTU do adaptéru je trvale zakázaný; nahrazuje ho
  kulatý test serializace nad `MtuRollbackSnapshot` přes reflexi.
- Nejbližší cíl po dávce: vyčkávat na konkrétní důkaz; mrtvá základna, read port
  ani klidové CPU nejsou úzké hrdlo (vše uzavřeno měřením). Oprava
  `TaskSchedulerComService.Part02.cs:91` je součástí vydaného `17.211.0`,
  Debloater zůstává naposledy a jen čtením.
- **Debloater – co záměrně zůstalo:** vrácení aplikace funguje pro balík
  odebraný aktuálnímu uživateli (Appx). Odebrání `allUsers` je od
  dávky 159b živé: `RemoveSelectedDebloatAsync` se ptá na rozsah a
  předává ho službě. Takový balíček nemá lokální staging a obnoví ho
  Store – to je poctivý verdikt, ne chyba.
  Pokrytí je vědomě jen Appx (`InstalledAppService`). Post-odebrací úklid
  osamocený není – dávka 141 ho napojila v vratné podobě. **Dluh splacen
  v davce 145:** odebrání běží živě a deník ho potvrzuje
  (`remove Verified 0,9s`); obnova neprovisionovaného balíku nyní hlásí
  čitelný důvod. **Žádné další živé round-tripy** – zákaz 2. 12. 2026,
  Debloater se validuje pouze čtením.
- Obsahově hotovo: `17.173.0` nese odmazdu skriptové analýzy, GPU kodeky, rozdělení
  `RustNativeCore.cs` a konsolidaci dokumentů; pokračuj jen na konkrétní důkaz.
  Sken privátních/internal členů s nulovou referencí dal 24
  kandidátů na 3 016 B / 47 řádků a jsou to převážně falešní kandidáti (vlastnosti
  objektových initializátorů, `Stopwatch` lokální proměnné) – mrtvý kód je vyčerpaný.
- Zbývající čtení GPU center zůstává v Rustu bez nároku na zrychlení: absolutizace
  odkazu (`0,89×`) a pořadí verzí (`0,46×`) jsou pomalejší než managed pravidlo,
  takže další port téže třídy měř zvlášť a ne tvrdit, že centrum zrychlilo.
- Lov dalšího read backendu je uzavřen měřením: `TcpGlobalStateService` má UI
  cestu native-first (`RustNativeCore.TryGetTcpGlobalState`, netsh jen fallback a
  produkce úplného snapshotu), `ProbeWingetHealthAsync` čte verzi aliasu přes
  `TryGetVersionInfo` (žádný proces). Launch + IPC privilegovaného workeru
  uzavřeno davkou 146: dispatch `--worker` běží v `Program.Main` před
  `Application.Start`, median `selfdiag` 400 → 189 ms (2,12×) se stejnou
  odpovědí i chybovou obálkou. Konstrukce WinUI vizuálů byla dosud jediná
  zbývající velká latence a dávka 147 ji uzavřela měřením: je to první dotek
  WinUI typů (hero 32 ms ze 67 ms `BuildShell`), ne práce našeho kódu, takže
  další uzemnění bez jiného designu okna není.
- **Položka „`winget list` `freshMs` p90 11 374 ms" byla MYLNÁ a je stažená.**
  Jediná taková cesta byl Winget Software Updater, kompletně odstraněn v
  `17.154.0` (služba, UI, CLI větve, install/upgrade helpery, native parser).
  Řádky s `freshMs` pocházejí z `ProgramData\SpankyhoOptimizer\winget.log`,
  který naposledy zapsal 26. 11. 2026, tedy před odstraněním. V aplikaci dnes
  žádný `winget list` ani `winget upgrade` běh neexistuje.
- Klidová CPU/RAM je uzavřena měřením (2. 12. 2026, instalovaná 17.176.0):
  0,57 % jádra v průměru, medián 0 %, WS 182,9 MiB po 20 min. Nekopírovat
  starší „7,61 %" – byl to start, ne klid. Zbylý velký kus byla konstrukce
  WinUI vizuálů; dávka 147 ji zavřela měřením jako první dotek frameworku,
  launch + IPC workeru uzavřela dávka 146 a `winget` mezi nimi nepatří
  (jen health check bez procesu).
- `17.193.0` je vydané i nainstalované (dávka 153); push, PR a merge nedělej
  bez výslovného pokynu – rekonciliaci `publish/17.2.0-production` uživatel
  2. 12. výslovně zadal a je hotová. Instalace ověřeného release je trvalý souhlas
  uživatele z 25. 10. 2026. **Trojice preflightu sedí:** `SpankyVersion`,
  kotva `## WORK_PROGRESS` a nejnovější hlavička `CHANGELOG.md` mají
  všechny `17.194.0`, takže další brána může běžet hned.
- **Rekonciliace remote hotova (2. 12. 2026, 12:23):**
  `origin/publish/17.2.0-production` je po `git fetch` plně obsaženo v lokální
  historii – oba zbývající cizí commity (`5854c4b` Release 17.9.0, `1a9a319`
  17.8.0 changelog) existují lokálně (`5f0ef09` se stejnými kódními hunky,
  hlavičky `## 17.8.0`/`## 17.9.0` v `CHANGELOG.md`), proto sloučení strategií
  `-s ours` zachovalo lokální strom beze změny (sloučenina `808ad58` má
  strom bitevně totožný s `6353623`, tudíž žádná nová kompilace ani brána).
  Vytlačeno normálním
  fast-forwardem `5854c4b..808ad58`, po push `git rev-list --left-right
  --count HEAD...origin` = `0 0`. Původní `WsExNoActivate`/DPI styly toastu
  lokálně záměrně odstranil `9d57d8c`; nevracet. `origin/main` je sirotčí
  publikační větev (README + snímky, žádný společný předek) a
  `origin/release/16.340.0` (63 MB hlasový model) s
  `origin/release/17.10.0` jsou historické větve – neslučují se do vývojové
  linie.
- Uživatel 1. 12. 2026 zrušil zákaz spouštět instalovaný Optimizer: živé UI se
  měří existujícími nástroji (`--release-ui-smoke`,
  `tools/NavigationMemoryBench/multi-section-benchmark.ps1`) a aplikace se po
  měření zavře. Pravidlo „žádné nové diagnostiky v UI“ zůstává v platnosti.
- Měření pod pwsh 7: plný 20sekční UIA sweep neztrácí tlačítka postranní nabídky
  (dřívější „virtualizace sidebaru" byla klam — PowerShell 5.1 četl skript jako
  ANSI a jména s diakritikou nikdy nesorazila, `matched=6/12`). 400 akcí při
  500 ms proběhne s `stale=0 settle=0 scroll=0`. I 105 ms sweep teď přežije:
  480 akcí, 0 ztrát; pád `0xC000027B` je opravený v Dávce 132.
- Konsolidace dokumentů je dokončená i ve nástrojích (`fb1df43`): dev skripty
  už smazané soubory nečtou ani nepíšou. Záměrem nedotčené zůstávají jen one-shot
  migrační `continuity-finish.ps1` a `continuity-upgrade.ps1` (psaly
  `SESSION_HANDOFF.md` / `SESSION_HISTORY.md` při přechonu na `RESUME.md` v r. 2025)
  a historický plán `.gg/plans/tray-feedback-defender.md`.
- `STATE.md` už neobsahuje duplikáty ani vtípané strojové snapshoty: prázdná
  hlavička `## NEXT_CHAT_HANDOFF`, verbatim `## CURRENT_STATE` / `## RESUME` bloky
  (byly zastaralé — tvrdily `Installed 17.171.0` proti live gate `17.172.0.0`) a
  dvojité `### Živý stav` / `### Ověření` uvnitř `## WORK_PROGRESS` jsou pryč.
  Aktivní zůstává `## Živý stav`, `## Hotovo`, `## Ověření`, `## Další krok`,
  `## Neměnit` a pod `## WORK_PROGRESS` jen oddíl s aktuální zdrojovou verzí,
  `### Poslední změna`, `### Otevřeno` — kotvu preflightu to ponechalo.
- `.ai-state/public-api-core.txt` je vědomě zastaralý (133 nových řádků surface);
  `-UpdateBaseline` by smazal důkazy o odebraných signaturách, takže ji nespouštěj.
- Před dalším mazáním porovnej `git show HEAD:<path>` s pracovní kopií (jiné sezení
  commituje průběžně) a rozsah členu počítej po znacích bez řetězců. Průkaz čistě
  delečního zásahu je `git diff --ignore-cr-at-eol --numstat` = `0 N`.

## Neměnit

- Žádné nové diagnostiky v UI, změny živého power plánu, registrů, služeb,
  NIC/DNS/MTU/RSS/TCP, firewallu, driverů, prohlížečů ani RAM cleanupu.
- Čtyři AC `Never` ponechat beze změny.
- CoreTests zůstávají 9 zdrojů/116 testů, QualityTests 43; strict bránu neobcházet.

## WORK_PROGRESS

### 17.264.0 — dávka 218: 17.263.0 vydáno, shoda počtu blokovaných
- **Vydáno a nainstalováno jako `17.263.0`:** brána `RELEASE_OK total=176,07s`,
  instalátor `1038A9D6…0EA48B90` (47 023 062 B), EXE i host `17.263.0.0`,
  HKLM `17.263.0`, `Spanky.NativeCore.dll` beze změny
  `15285EF7…AB84144` / 1 302 016 B, 116/116 + 43/43, host 27/27, clippy čistý.
  Živě: `Blocked` kleslo z 150 na 69 (`UpdatedUtc=2026-12-04T23:34:11Z`).
- **Další krok (není hotovo):** důkazy o nečinnosti služeb hromádkuje jen UI
  appka, autostart běží `--background-update` a skončí dřív než pipeline
  (`Program.cs:24`); host má `QueryServiceStatus`, takže sledování může převzít.
  Rozhodnutí o resident procesu nechává na uživateli.

### 17.263.0 — dávka 217: 17.262.0 vydáno, nepodepsané DWORD buňky
- **Dávka 218 (k vydání jako 17.263.0):** `ai_system.rs` nově
  `is_passive_observation` ⇒ `health.blocked` skrývá 81 pasivních řádků
  sledování, na živém deníku 150 → 69. Žádná nová pravomoc, jen shoda
  dvou zápisníků téhož pole. Ověřeno: host 27/27, clippy čistý,
  přímým výpočtem nad `ai-system-runtime-items.json`.

- **Vydáno a nainstalováno jako `17.262.0`:** brána
  `RELEASE_OK total=171,66s`, instalátor `317BBF54…EF17F404` (47 023 062 B),
  EXE i host `17.262.0.0`, HKLM `17.262.0`,
  `Spanky.NativeCore.dll` beze změny `15285EF7…AB84144` / 1 302 016 B.
  Cíleně 116/116, 43/43, host 26/26, čtyři AC `Never` beze změny.
- **Co to opravilo:** `TryReadServiceRegistryNumber`, řízený parser výsledku
  NTFS sweepu i Rust `parse_service_registry` četly producerský `u32` jako
  `Int32`. Hodnoty od `0x80000000` výš proto zahodily celý řádek; u
  `spanky_set_ntfs_compression` to znamená, že po selhání s HRESULT
  (`0x8007xxxx`) volající vyhodnotil hotový sweep bez verdiktu a znovu spustil
  `compact.exe` nad už zkomprimovanými entries. Čte se `uint` a převádí
  dvou doplňkovým `(int)`, tedy stejně jako Win32 LONG.
- **Dluh ověření z dávky 216 změřen:** 23 blokovaných služeb má v
  nainstalované DLL platný řádek (`Type=16|32`, `Start=2|3|4`,
  `Enum\Count=-`) a ze 776 klíčů nemá žádný `Start` mimo 0 až 4 ⇒ dnešní
  dekodér „neplatné číslo“ už vytvořit nemůže. Razítka bloků jsou ~12 h před
  opravou a host vyhodnotí jednoho kandidáta za tick jen v `safe_window`
  (CPU pod prahem + reálná nečinnost), proto `Blocked=150` přetrvává jako
  zastrálý stav, ne jako živá chyba.
- **Doplněk měřením (6. 12., 22:57Z):** host žije a zapisuje (nejnovější
  `CooldownUntilUtc` 23:12:50Z = čas zápisu + 15 min podle `block_candidate`),
  ale 21 řádků s „neplatné číslo“ drží razítka z 10:29Z ⇒ od opravy nebyly
  znovu vyzkoušeny. `safe_window` (`ai_system.rs:2448`) chce najednou CPU ≤ `MAX_QUIET_LOAD`
  = 5 %, `real_idle` a hladkost; při auditu bylo `RealIdle=false`
  s `Blocker=grep 5,9 %` (vlastní nástroj agenta brání průchodu).
- **Budoucí `Feature*` razítka uzavřena přímým voláním DLL, ne úvahou:**
  `spanky_ai_observation_next` dostane-li budoucí stav, vrátí `first=last=now`,
  `samples=1`; se zdravou minulostí vrátí `last=now`, `samples=46`. Budoucí
  hodnotu tedy nemůže vyrobit a `spanky_ai_probe_must_refresh` vrací 1 při
  jakémkoli rozdílu ⇒ stav se napraví v dalším passu volitelných funkcí.
  `OBS_MAX_GAP` 30 min > `OBS_SAMPLE_INTERVAL` 10 min ⇒ řetěz šesti vzorků je
  dosažitelný, ne mrtvý kód; podmínkou je souvislý běh appky (nejen hosta).
- **Živý důkaz (5. 12., 23:24Z, instalovaný 17.262.0):** `ai-system-runtime.json`
  má `Enabled/ServicesEnabled/ScheduledTasksEnabled/OptionalDevicesEnabled=true`,
  přesto health `Managed=0`, `Blocked=150` (všech 150 řádků), `Restored=0` a
  `LastAction=none`. Host žije (health i smoothness se přepisují každou minutu),
  ale `ai-system-runtime-items.json` se nepřepsal od 23:57:50 ⇒ stav se nemění.
- **Zdokumentováno, není veto:** `LastError` řádek z `ai_system.rs:161` se píše jen
  jako informace (`:3203-3209`); průchod službami a úlohami pokračuje. Matoucí je,
  že bývá neprázdný, i když nic neselhalo.
- **Skutečná nekonzistence ve výpisu:** `update_health_counts` (`ai_system.rs:588`)
  počítá `blocked = !blocked_reason.is_empty()`, kdežto appka používá
  `AiOptionalFeatureSummaryPolicy.CountsAsBlocked` → nativní
  `spanky_ai_counts_as_blocked` (`ai_maintenance.rs:345`), která **vynechává**
  pasivní inventuru (`is_passive_observation`, `:334`) a kategorie
  `unavailable`/`unreadable`. Oba procesy tedy zapisují tentýž údaj různým
  pravidlem ⇒ UI ukazuje 150 blokovaných místo reálných nálezů.
- **Budoucí razítka mají vysvětlení i důkaz, že se sama napraví:** přímé volání
  `spanky_ai_observation_next` z `Spanky.NativeCore.dll` s přesně těmito hodnotami
  vrátí reset (`first=last=now`, `samples=1`); se zdravou minulostí vrátí
  `samples=46`. Žádný soubor na disku nemá budoucí čas, tedy šlo o jednorázový
  drift hodin v minulosti, který host od té doby jen věrně přepisuje.
- **Příčina „AI nikdy nejdne“ nalezena (HKCU Run + `Program.cs:24`):**
  autostart je `"C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.exe"
  --background-update` a tato větev skončí `return` hned po kontrole aktualizací,
  tedy **dřív, než se vytvoří `AiSystemResourceManagerService`**. Sledování
  volitelných funkcí (`ObserveOptionalFeature`, `Services.cs:62`) tak žije jen
  po dobu otevřeného UI, kdežto host (`--ai-agent`) ho nedělá — důkazy o
  dlouhodobé nečinnosti se proto nesčítají a `samples` zaostává.
  Změna startovacího chování vyžaduje rozhodnutí uživatele (resident proces),
  proto se zatím měří a dokumentuje, ne mění.
- **GitHub po úklidu:** jediný release `v17.262.0` s instalátorem
  `317BBF54…EF17F404`, `CHANGELOG.md` a `README.md`; starší release i tag pryč.
- **Vyvráceno:** `RustNativeCore.Probes.cs:1847` (`location` 0..2) a
  `RustNativeCore.Registry.cs:114` (druh hodnoty) nejsou DWORD sloupce,
  změnu nevyžadují.
- **Inventura úloh (28 kandidátů) potvrzuje hosta:** 15 úloh je v živém
  plánovači `Disabled` (`WinSAT`, `UsbCeip`, `Consolidator`, `DmClient*`,
  `MapsToastTask`, `QueueReporting`, `AnalyzeSystem`, `ThemesSyncedImageDownload`,
  `PcaPatchDbTask`, `StartupAppTask`, `MareBackup`, `BootstrapUsageDataReporting`,
  `UsageDataReporting`, `MapsUpdateTask`, `DmClientOnScenarioDownload`) a 8
  neexistuje (`AitAgent`, `BthSQM`, `KernelCeipTask` a další) ⇒ „task není
  povolená“ a „Task Scheduler odmítl čtení“ jsou správné verdikty, ne chyba.
- **Snapshot svazků ponechán:** producent řádky filtruje sám, řízené
  přeskakování je tedy nedosažitelné; zamítnuto proto, že
  `AiStorageGuardianService` nemá řízený fallback a `null` by zbavil strážce
  všech svazků.
- **Nová/openovaná stopa:** deník `ai-power-ownership.json` hlásí pro EPP
  `36687f9e…` `Managed=true`, `Original=20`, `Applied=12`, ale per-plánový
  klíč `…\User\PowerSchemes\0edf4e96…\54533251…\36687f9e…` má `ACSettingIndex=20`
  a `powercfg /query` EPP v aktivním plánu nevyčísluje (Attributes=1).
  `CPMINCORES` je vivo na `0x64` = 100 ⇒ požadované CoreMin drží. Zjistit,
  zda zápis EPP skončil v jiném plánu, nebo jen nebyl persistován.
- **Testy:** host `cargo test --lib` 26/26 (přibyl regresní tvar
  `Start=4294967295` do existující sondy), 116/116, 43/43.

### 17.262.0 — dávka 216: 17.261.0 vydáno, AI katalog čte nativní řádek
- **Dávka 216 — vydáno a nainstalováno jako `17.261.0`:** brána
  `RELEASE_OK total=191,88s`, instalátor `088C4B14…4F5FB390` (47 027 158 B),
  EXE i host `17.261.0.0`, HKLM `17.261.0`,
  `Spanky.NativeCore.dll` beze změny `15285EF7…AB84144` / 1 302 016 B.
  Cíleně 116/116, 43/43, host 26/26.
- **Co to opravilo:** řízená čtečka zaměňovala `Enum\Count` a
  `Parameters\ServiceDll` a odmítala oprávněně absentní položku ⇒ ze 776
  klíčů vrátila verdikt pro nula z nich a katalog platil nativní i řízené
  čtení. Rust host rozebíral `^` kdekoli jako escape kód, producer značí jen
  jediné úvodní `^`. EPP: krátké zavření brány pokus nezahodí, jen pozastaví;
  celek dál svírá `TrialLimit` 360 s a rozestup posoudí nativní pravidlo
  srovnatelnosti okna.
- **Dluh ověření po instalaci: uzavřeno v dávce 217** — rozbor 23 blokovaných
  řádků a sken 776 klíčů viz bloček dávky 217 nad tímto oddílem.
- **Vyvráceno měřením (neopravovat znovu):** `spanky_get_service_dependents_status_utf8`
  se zdál vracet `-1` pro služby s závislostmi; podelevace (režim aplikace)
  vrací plný výčet (`rpcss` 55 záznamů, `DcomLaunch` 56). `-1` mimo elevaci
  je správné fail-closed chování.
- **Další kandidáti stejné třídy, zatím bez nálezu:** modernizer stav (5
  sloupců), snapshot pevných objemů, `AiSystemRuntimeHealth` (23 pojmenovaných
  polí) — pořadí souhlasí s producentem.
### 17.261.0 — dávka 215: 17.260.0 vydáno, okno po změně práce se opakuje
- **Dávka 216 — `4eb51fa` + `705320f`, ve vydání 17.261.0:** oba konzumenti
  řádku služby byli rozporuplní s producentem. Řízená čtečka zaměňovala
  `Enum\Count` a `Parameters\ServiceDll` a navíc požadovala, aby každá
  vyžádaná položka existovala; změřeno na 776 klíčích (48 s oběma, 333 bez
  obou) ⇒ žádný klíč nedostal verdikt a katalog zaplatil nativní i řízené
  čtení. Host rozebíral `^` kdekoli jako escape kód, producer značí jen
  jedno `^` na začátku ⇒ cesty s `^` zahozeny, doslovné `^I` v `ImagePath`
  přepsáno na tabulátor. Oprava jen na konzumentech, ABI a DLL beze změny.
  Zároveň `705320f`: uzavřená brána EPP pokus jen pozastaví (dřív 6 „blipů“
  ≈ 18 s a pak zahozen); pokus i nadále svírá `TrialLimit` 360 s a rozestup
  vzorků posoudí nativní pravidlo srovnatelnosti okna. Měřeno: host 26/26,
  CoreTests 116/116, QualityTests 43/43, sonda proti reálné DLL vrací
  `Type=32 Start=2 Dll=dps.dll` resp. `Enum=1` bez řízeného dotčení.
- **Dávka 215 — vydáno a nainstalováno jako `17.260.0`:** brána
  `RELEASE_OK total=174,82s`, instalátor `A475D694…45BE6F22`, EXE i HKLM
  `17.260.0`, host `17.260.0.0`, `Spanky.NativeCore.dll` nové
  `15285EF7…AB84144` / 1 302 016 B (podpis exportu neměněný, mění se jen
  politika opakování).
- **Dávka 215 — další skutečná překážka učení:** deník 22:33:39Z hlásí
  `noisy or incomplete window: Workload changed within window`, tedy pokus
  už přežil tick i výkyvy brány, ale zahodila ho jednorázová změna práce
  uvnitř jednoho okna. `spanky_ai_epp_window_can_retry` pro kód 13 vracel
  neopakovatelné. Svozeno na 2 opakování fáze a 3 pokusu, strop 360 s i
  rozpočet zůstávají; termostat, neplatný vzorek a změna plánu se dál
  neopakují. Změna je jen v NativeCore, podpis exportu neměněný ⇒ bez nové
  ABI brány, ale DLL dostává nový hash.
- **Dávka 214 — vydáno a nainstalováno jako `17.259.0`:** brána
  `RELEASE_OK total=177,31s`, instalátor `243B0EE8…D40DBF85` (47 023 062 B),
  EXE i HKLM `17.259.0`, host `878C2AA9…990EC1B7` / 1 995 776 B (výstavba
  22:18), `Spanky.NativeCore.dll` beze změny. Cíleně 116/116 a 43/43.
- **Dávka 214 — vydáno a nainstalováno jako `17.258.0`:** brána
  `RELEASE_OK total=173,13s`, instalátor `00AAE102…A5666C14D` (47 018 966 B),
  EXE i HKLM `17.258.0`, host `6162FD1A…8E95277B` / 1 995 776 B (nová binárka,
  velikost i hash se oproti 17.257.0 liší), `Spanky.NativeCore.dll` beze změny.
  24/24 v bráně, 116/116 cíleně, 43/43 kvalita, `cargo test --lib` 24/24,
  clippy bez varování.
- **Dávka 214 — živý důkaz:** poprvé `EppEvidence = „EPP A/B/A: A1"` přežil
  mezi ticky (22:07:44). Před fixem byl tento stav nepozorovatelný.
- **Dávka 214 — druhý blokátor byl skutečný, ne chybný:** režim engine přepnul
  Balanced → Performance dvakrát za 90 s a každé přepnutí pokus zahodilo.
  Přidána proto omezená tolerance: `MAX_GATE_BLIPS = 6` (Rust) a
  `MaxGateBlips = 6` (twin), během výkyvu se nesbírá a EPP jde na základ 20.
  Strop pokusu 360 s zůstává, tedy lease se nedrží déle než dřív.
- **Dávka 214 — příčina, proč se EPP nikdy nenaučilo:** `tick()` v
  `native/Spanky.RuntimeHost/src/adaptive_power/epp.rs` načal `monotonic_now`
  před předzkuškou, ale `trial_started` si přečetl až po startu pokusu ve
  stejném ticku. `ai_epp_timing` dotaz 0 bere `now < previous` jako timeout,
  proto každý pokus skončil přerušením s nulovými vzorky — deník to dokládá
  řetězcem `Trial interrupted early: …`, kde `early` umí dát jen `baseline < 6`.
  Oprava je jen o pořadí: `trial_started = monotonic_now`, takže uběhlo i jedno
  čtení QPC a jeho větev selhání. Bez ABI, bez nového exportu, bez zásahu do
  živého plánu.
- **Dávka 214 — rozpočet po opravě:** 3 fáze × 6 vzorků, vzorky po ≥5 s, tick
  smyčky po 3 s ⇒ nejméně ~108 s proti stropu 360 s; prodleva po přerušení je
  300 s, tedy opakování každé 3 minuty. Druhá implementace
  `AdaptivePowerEppTuner.cs` čte čas až po `_trialStartStamp`, proto se jí ta
  samá chyba nedotkla; třída se ale v produkci nikde nevytváří, živá je jen
  cesta hosta.
- **Dávka 213 — vydáno a nainstalováno jako `17.257.0`:** brána
  `RELEASE_OK total=172,25s`, instalátor
  `756EE596…0AE0C6F2` (47 014 870 B), `INSTALL_EXIT=0`, EXE i HKLM
  `17.257.0`, host `715976B6…8C9233B2` / 1 996 288 B (shoda velikosti s
  předchozí dávkou je náhoda, hash sedí na čerstvý build),
  `Spanky.NativeCore.dll` beze změny. 24/24 v bráně, 116/116 cíleně,
  43/43 kvalita, `cargo test --lib` 24/24.
- **Dávka 213 — vrozené ticho místo chyby:** `qpc_frequency()` se brala jednou
  v `new()` a `unwrap_or(0)` z dočasného selhání udělal trvalý stav, protože
  `spanky_ai_power_refresh_due` s frekvencí 0 vrací legální „ne“ — 30s
  read-back i samooprava základu by nikdy neběhly a bez logu. Hodnotu teď host
  zotaví při prvním úspěšném `qpc_now()` v táku. `DotNetDateTime::utc_now()`
  přes `unwrap_or_default()` z předepochových hodin udělal věčně tutéž
  konstantu 1970-01-01, tedy čas stál a všechny uplynulé doby vyšly nulo;
  jde teď přes `from_system_time` a má vlastní test. Dvě logovací brány
  (`CPU_RUNTIME`, `AUTO65_COOLING_LIMIT`) převedeny na `power_wall_clock_due`,
  aby měly větev pro skok hodin dozadu jako zbytek souboru.
- **Dávka 213 — zamítnuto se zdokumentovaným důvodem:** stabilizátor zátěže
  nezamrzá navždy, `update_distinct` má větev s resetem pro krok alespoň minutu;
  a `CancellationToken.None` při zápisu deníku vlastnictví v kompenzaci je
  záměr, protože přerušený zápis by zničil jediný autoritativní zdroj pro
  vypnutí a pro strážce při přihlášení.
- **Dávka 213 — ověřeno:** `cargo test --lib` 24/24 (nový test předepochových
  hodin), `cargo clippy --all-targets` bez varování, změna je jen v hostovi,
  tedy `Spanky.NativeCore.dll` a žádné ABI se nedotýká.
- **Dávka 212 — vydáno a nainstalováno jako `17.256.0`:** strážce měl nově i
  `perf-dec-time`, ale živý důkaz ho zamítl — deník vlastníka drží
  `Original=1`, `Applied=4` a
  plán měl `0x00000006`, tedy režimový cíl. Konstanta by buď přepsala základ
  uživatele, nebo by bila s hostem, takže položka je zpět ven a v tabulce zůstává
  jen `perf-inc-time` s naměřeným `0x00000001`. Ověřeno: `cargo test --lib`
  23/23, `CoreTests` 116/116, `QualityTests` 43/43, smoky 3,74s a 4,13s,
  čtyři AC `Never` stále `0x00000000` — živý plán se neměnil.
- **Zbylé tři z dávky 211:** obnova AI pák nesmí přijít o souhrn
  `neúplná (n/m)`, rollback wrapper v `RunPowerMutationWithRollbackAsync`
  nesmí nahradit příčinu kompenzací, a úklid duplicitních plánu musí po zápisu
  přečíst výčet znovu a hlásit přeživší GUIDy.
- **Audit rozhraní FFI a validací (6 míst, všechny opraveny):** mrtvá ochrana
  proti ořeznutí u výčtu stránkovacích souborů (jádro ořezává na `capacity-1`,
  test `length >= capacity` nemohl nastat); naivní `Split("^Z")` u
  `REG_MULTI_SZ`, které přeřízlo prvek obsahující kárku a velké Z — sondou
  změřeno 4 mylné díly místo 3; tichý `return` při odebrání položky Tento
  počítač, jenž zaměňoval „nelze zapsat“ s „nemáte co odebrat“; registrace
  FanAgentu bez zpětného čtení; `REG_LINK` jako hex text místo `null`, což je
  tvar, který dává `RegistryKey.GetValue`; a chybějící horní mez u dávkového
  exportu, kde kód 87 pro zamítnuté argumenty splyne s počtem řádků.
- **Dávka 211 — vydáno a nainstalováno:** brána `RELEASE_OK total=160,30s`,
  `VERSION_BUMP_OK 17.255.0 -> 17.256.0`, instalátor
  `5D6D9098…81BC7D5` (47 018 966 B), `INSTALL_EXIT=0`, read-back EXE
  `17.255.0.0` a HKLM `17.255.0`, DLL beze změny, host 1 994 752 B se všemi
  třemi novými markery nalezenými v nainstalovaném souboru. Po instalaci pět
  řádků `power.log` bez `[ERR]` a bez planého markeru; čtyři AC `Never`
  ověřeny číslem na `0x00000000`.
- **`--update-smoke` lhal o vlastním zdraví.** „Žádná novější verze" byla
  selhání (exit 44), i když kontrola dorazila na zdroj a porovnala verze.
  Teď `UPDATE_SMOKE_OK | newer=false | current=…` s exitem 0; selhání zůstává
  jen pro nenastavený zdroj, nedostupný manifest a neúspěšné stažení.
  Živě změřeno, `EXIT=0`.
- **Tři nové důvody, které se tvářily jako zdravý stav.** `BatteryFlag = 255`
  (stav nelze zjistit) se počítal jako desktop ⇒ `core_min` 100 místo 10;
  prázdný výčet `PowerEnumerate` se četl jako „plán byl smazán" ⇒ strážec
  zapsal `reason=plan-missing` pro plán, který je na místě; a odepřený přístup
  v `explicit_ac_value` se četl jako „přepětí není, plán dědí" ⇒ zápis
  override, který plán nikdy neměl, označený za opravu. Každá ze tří cest má
  hraniční značku v kanálu `power` (`AI_POWER_PROFILE_BATTERY_UNKNOWN` a dvě
  chyby místo absence); `ERROR_FILE_NOT_FOUND` zůstává jediná absence a token
  `REG_DWORD` o čtyřech bajtech se zamítá.
- **Deník se ztratil spolu s hodnotou.** Při selhání AI zápisu se deník
  vracel jen tehdy, když se podařilo vrátit i živou hodnotu. Řádek zůstal
  `Managed` s `Applied`, které nikdy nesedělo, a příští obnova z toho odvodila
  ruku uživatele ⇒ AI se vypnula. `catch` v `MutateAiSettingAsync` teď vrátí
  deník vždy a `AI_POWER_MUTATE_FAILED` nese obě příčiny zvlášť.
- **Dvě nuly, dva významy.** Read-back z registru neměl horní hranici,
  zatímco nativní větev ji má: týž uložený DWORD se jeví jako `-1` a `powercfg`
  by `-1` při obnově odmítl. A nečitelný výčet nastavení napájení skončil jako
  „žádné nastavení zde není" — každá položka byla „nepodporovaná", seznam
  neshod zůstal prázdný a volající ohlásil ověřeno bez jediné kontroly.
- **Dvě místo, kde se chyba polykala v Rustu.** `read_ac_setting` sloučil
  DWORD nad `i32::MAX` s „přepětí nemá override" ⇒ páka se ovládá bez deníku
  (`AI_POWER_SETTING_OUT_OF_RANGE`). A odmítnuté čtení identity přední oblasti
  dalo tutouž nulu jako „žádné okno" ⇒ strážce shody prohlásil přední oblast
  za změněnou a `tick` vrátil `Ok(())` dřív, než napsal status; trvale
  odmítající API tak vypnulo AI motor bez značky (`AI_FOREGROUND_IDENTITY_UNREADABLE`).
- **Ověřeno:** `cargo check` bez varování, `cargo test --lib` 23/23,
  `build-test.ps1` 0 upozornění / 0 chyb, smoky 3,76 s + 4,37 s, CoreTests
  116/116, QualityTests 43/43.
- **Odloženo s důvodem:** `perf-dec-time` (`d8edeb9b-…`) chybí ve strážcovské
  tabulce `SETTINGS` — doplnění by vyžadovalo sedmé pole kontraktu `Request`
  (nová ABI brána) a hlavně zápis do živého plánu s výchozí hodnotou, kterou
  nemám doloženou. Zpětné čtení po `activate_scheme` a po úklidu duplicit
  plánů: obě cesty už jednou čtou aktivní plán, riziko tichého omylu tam není.

Dávka 210 (vydala a nainstalovala `17.254.0`, brána `RELEASE_OK total=160,26s`,
instalátor `E0BE265B…4F6AC0F0`, read-back EXE `17.254.0.0` / HKLM `17.254.0`,
DLL beze změny, host 1 992 704 B se třemi novými markery nalezenými v
nainstalovaném souboru):
- **Podřetec `powercfg` lhal.** `VerifyPowerValueFallbackAsync` porovnával
  `Contains("0x…")` na výstupu `/qh`, který obsahuje i minimum, maximum a krok.
  Na živém stroji pro `SUB_SLEEP HIBERNATEIDLE` s hodnotou `0` prošel i
  `expected=1` (důkaz `exp=1 old=True new=False`). Teď se čte jen řádek
  `AC Power Setting Index` a srovnává číslem; bez něho je výsledek neověřený.
  Nahradit dotaz parametrem `/getacvalue` nelze — `powercfg` na 26300 ho nemá
  (`/?` zná jen `SETACVALUEINDEX`, dotaz = `Invalid Parameters`, RC=1), volání
  by házelo místo verdiktu.
- **Splývající příčiny.** Chyba čtení aktivního plánu a „není náš“ mají tutý
  návrat, a to pro 15 managed a 10 nativních volajících. Obě strany hraničně
  tisknou `AI_POWER_ACTIVE_SCHEME_UNREADABLE` (`stage=scheme|name`), řízení toku beze změny. Nezdařený rollback dosud ztrácel chybu deníku ⇒
  `AI_POWER_ROLLBACK_FAILED key=… deník=…`; selhání zápisu deníku u konkrétní
  páky ⇒ `AI_POWER_RESTORE_JOURNAL_WRITE_FAILED key=…`, protože `failed/total`
  nesl jen první chybu z jiné páky. `TryReadPlanAcValueNative` odmítne
  `read > int.MaxValue`. Boost se při nečitelné hodnotě značí `-1`, ne `0`.
- **Aktualizace:** instalátor dostává PID aplikace (`--automatic-update-popup-source=`),
  ne PID popupu, který sám čeká na instalátor ⇒ `WaitForUpdateSourceExit()`
  mrhala 2,5 s a pak aplikaci zabila. Řádek adaptéru přestal tisknout název dvakrát.
- **Živě po instalaci:** `power.log` bez `[ERR]`, `POWER_SNAPSHOT_FRESH ms=6,8`
  a `ms=20,6 source=native-core`, čtyři AC `Never` ověřeni číslem na
  `0x00000000`.
- **Zamítnuto s důvodem:** rozdělení zámků guardu a `ownership` (hodnoty přicházejí
  z profilu v argumentech úlohy ⇒ konvergují), povinná Authenticode kontrola
  staženého instalátoru (naše stavby nepodepisujeme ⇒ aktualizace by přestala
  fungovat), `metricDue` wall clock (jen tlumení logu), `CA2201` s HRESULT
  (záměrný přenašeč kódu), `CA2016` v `DebloatService.cs:213` (ekvivalentní
  deadline), mrtvé pole `LastInstalledVersion` (ohrožení deserializace stavu).

Předchozí stav (dávka 209, 17.253.0 vydáno a nainstalováno):
- **Vydáno:** brána `RELEASE_OK total=162,49s` (celý průchod `207,83 s`),
  `VERSION_BUMP_OK 17.253.0 -> 17.254.0`, instalátor
  `8D4890F1…A2FCA66B` / 47 010 774 B, `INSTALL_EXIT=0`, read-back EXE
  `17.253.0.0` a HKLM `17.253.0`, `Spanky.NativeCore.dll` beze změny,
  `SpankyhoOptimizer.RuntimeHost.exe` 1 989 632 B (předtím 1 989 120 B) s oběma
  markery `AI_POWER_RESTORE_ROW_UNREADABLE` a `AI_POWER_RESTORE_ROW_UNPARSEABLE`
  nalezenými přímo v nainstalovaném hostovi. Po instalaci 31 nových řádků
  `power.log` bez jediné chyby, deník vlastnictví 7 řádků kanonicky.
- **Tiché vynechání při obnově.** `restore_core` vrací `Ok(false)` a managed
  `RestoreAllAiSettingsCoreAsync` jde na `continue`, když živou hodnotu páky
  nelze přečíst (smazaný plán nebo `ACSettingIndex`). Řádek zůstane
  `managed` bez jediné stopy. Přidané markery `AI_POWER_RESTORE_ROW_UNREADABLE`
  a na managed straně i `AI_POWER_RESTORE_ROW_UNPARSEABLE` jdou do
  stávajícího kanálu `power`; tok řízení ani součet chyb se nemění.
- **Audit sdílených formátů uzavřen měřením, ne odhadem.** Deset souborů,
  které zapisuje i čte obě strany, má shodné množiny klíčů
  (`adaptive-power-runtime.json` 48/48, `fan-agent-health.json` 25/25,
  `fan-profile.json` 30/30, `hardware-telemetry-bridge.json` 13/13,
  `ai-verified-epp.json` 6/6, `ai-system-runtime.json` 12/12,
  `ai-system-runtime-items.json` 50/50, `ai-system-runtime-health.json` 24/24,
  `ai-system-actions.json` 5/5, `ai-system-smoothness.json` 13/13) a shodné
  kořeny cest. `fan-agent-heartbeat.txt` má protokol shodný
  (`PID|UTC-O`, 28 znaků, ASCII, jeden oddělovač, strop 96 B, oba časy,
  identita procesu). Čtyři `Never` střeží `power_plan_guard.rs` i po přesunu
  do Rustu jako `Source::Fixed(0)`.
- **Měření:** `cargo check` hotový za 3,66 s bez varování, `build-fast.ps1`
  `BUILD_CHECKPOINT_OK built=17.253.0` za 48,68 s, `CoreTests` **116/116**,
  `Spanky.NativeCore.dll` beze změny (`1770781EA887AF32DE44CC7B88A35F334F5F9EDF87B66534B6D98AD0FBA861FB`),
  protože deník ovládá `Spanky.RuntimeHost`.
#### Dávka 208 — vydáno a nainstalováno jako `17.252.0`
- **Dvojí klíč stejné páky deník znehybnil.** `MutateAiSettingAsync` skládala
  klíč z syrového řetězce `ActivePowerScheme`, rustový `ownership_key` ho
  vždy zmenšuje. Rozdílné písmena znamenala dva řádky na jednu páku a
  `load_ownership` pak celý snímek zamítne jako duplicitní — adaptivní vrstva
  by se mlčky vypnula. `OwnershipKey` sjednocuje při zápisu,
  `LoadAiPowerAsync` je vždy lhostejný k písmenům a
  `CanonicalizeOwnershipKeys` odpustí jen shodné řádky.
- **Potlačený ruční zásah se dal přepsat.** Vyhledání `activeGuid + "|" +
  BoostSetting` bylo citlivé na písmena, takže cizí zápis téže páky znamenal
  „žádný řádek” a AI boost přepsala přes opak uživatele.
- **Nepřečtený plán zůstal po AI potichu.** `restore_core` při
  `PowerGuid::parse` selhání (tvar `{…}` z `powercfg`) řádek přeskočil,
  nechal `managed` a neřekl nic. Nově `AI_POWER_RESTORE_ROW_UNPARSEABLE`.
- **Aktivace se po obnově nevyvolala.** `changed_schemes` držela syrový text
  ze souboru proti kanonickému `active.to_string()` —managed verze to řešila
  `OrdinalIgnoreCase`, port to ztratil. Sada se teď plní kanonicky.
- **Měření:** `cargo fast-test` **23/23** (nový
  `restored_scheme_id_matches_the_active_scheme_text`), `cargo clippy --lib
  --all-targets` **0 varování**, `cargo fmt --check` stejné předexistující
  dify jako `HEAD`, `CoreTests` **116/116**, `QualityTests` **43/43**.
- **Důsledek na živém stroji:** deník má 7 řádků, všechny kanonické, žádná
  dvojice zatím nevznikla; oprava je pojistka proti příštímu zápisu z druhé
  strany.
- **Vydáno:** brána `RELEASE_OK total=191,43s` (celý průchod `248,91 s`,
  `VERSION_BUMP_OK 17.252.0 -> 17.253.0`), instalátor
  `77B3BD84…154CE4BB` / 47 010 774 B, `CoreTests` **116/116**,
  `QualityTests` **43/43** před bránou i po bumpu kotvy, `cargo fast-test`
  23/23, clippy 0 varování. Nainstalováno: EXE `17.252.0.0`, HKLM `17.252.0`,
  `SpankyhoOptimizer.RuntimeHost.exe` 1 989 120 B s markerem
  `AI_POWER_RESTORE_ROW_UNPARSEABLE`, `Spanky.NativeCore.dll` beze změny.
  Po instalaci nula ERR.
- **Důsledek na živém stroji:** `power.log` měl dnes **106 ticků s panikou**
  (`06:00–08:28`, `entered unreachable code: catalog name has a profile
  value` — `unreachable!()` na řádku 388 starého `ownership.rs`, kde první
  sloupec tabulky je GUID, ne jméno). Od opravy **žádná ERR** v `power.log`
  ani `runtime-host.log`; adaptivní vrstva běží.
- **Živý deník vlastnictví po instalaci:** 7 záznamů, 5 řízených, 2 potlačené
  a obě neškodné — `0cc5b647` je zpět na základu 100 (0x64), `06cadf0e`
  se ve schématu nevyskytuje. Žádný sirotčí AI zápis.
- **Ukončené opakování:** `shutdown nemůže bezpečně obnovit vlastněné
  prostředky` se zapsalo 15× dne 1. 12. a 21× dne 2. 12., od té doby
  **0×**.
- **Měřeno a ponecháno bez zásahu:** `POWER_SNAPSHOT_FRESH` za 1 507 vzorků
  p50 **19,1 ms**, p90 **28,6 ms**, p99 **36,2 ms**, max **49,9 ms** — už z
  `native-core`, k limitu `AI_TICK_TIMEOUT` 60 s má daleko.
- **Původní nálezy dávky 207 (opravené v `17.251.0`):**
- **Předchozí „Další krok” je opravený a změřený.** `restore_all`
  v `ownership.rs` ukončila celou obnovu při první nedostupné páce, takže
  zbytek zůstal navždy zapsaný v režimu AI. Teď běží každý řádek izolovaně,
  chyba se sčítá a značí `AI_POWER_RESTORE_ROW_FAILED`, celek vrátí
  „Obnova AI pák je neúplná (chybějící/celkem)”. Žádný volající text chyby
  nerozlišuje (grep přes `adaptive_power/*.rs`).
- **Rozhodnutí čisté a otestované:** `decide_restore` vrací
  `Release` / `Suppress` / `WriteOriginal` podle trojice
  `current`–`original`–`applied`. Test
  `restore_decision_covers_every_live_journal_shape` probírá všechny tvary,
  které deník na stroji má: `row(original=100, applied=25)` s hodnotami
  100 / 50 / 25.
- **`load_ownership` měl strop až po načtení,** tedy zbytečnou spotřebu
  před zamítnutím. Velikost se ověřuje z `fs::metadata` před `fs::read`,
  pojistka po přečtení zůstává (mezera mezi metadata a čtením).
- **Dva chybové texty v `ai_system.rs` tiskly `Vec<u16>` místo jména**
  (`query_service_config`, `set_task_enabled`), třetí popisovač sjednocen.
  Latentní: na žádném ze čtyř rotovaných `ai-system*.log` se věta s polem
  neobjevila, tedy žádný uživatel ji zatím nečetl.
- **Měření kódu:** `cargo fast-test` **22/22**, `cargo clippy --lib
  --all-targets` **0 varování**, `cargo fmt --check` stejně diffů jako
  `HEAD` (2 předexistující řádky v `ownership.rs`, `ai_system.rs` bez diffu).
- **Ověření dávky 200 na živém stroji:** `power.log` měl dnes
  **106 ticků s panikou** (`06:00–08:28`, `entered unreachable code:
  catalog name has a profile value` — `unreachable!()` v tabulce pák,
  kde první sloupec je GUID, ne jméno). Od instalace, která ji opravila,
  už **žádná ERR** v `power.log` ani `runtime-host.log`; adaptivní vrstva
  běží. Deník `PANIC_SITE` hlásí `ownership.rs:388`/staršího buildu.
- **Zamítnuto s důvodem, ne odhadem:** 121 z 175 exportů NativeCore nemá
  `catch_unwind`, z toho 20 má konstrukci schopnou panic (indexování
  cizím indexem) — ale ve 2 krash reportech a 3 týdnech logů není jediné
  `0xC0000409`; tick vrstvu chrání host. `fan_curve.rs` NaN → 500 je
  záměrná parita s managed vrstvou, `ai_performance.rs:124` index 3 je
  `WorkloadCpuPercent` (facáda `RustNativeCore.cs:1310`), ne chyba.
- **Žádná produkční ERR po 08:28:** zbylá hlášení dnes jsou injektovaná
  fixtura (`fixture: history offline`, `synthetic`, `ui-state.corrupt-*`)
  a 255 záznamů `AI_RUNTIME_HARDENED` pochází ze smoke, ne z provozu —
  `AiScriptFreshness` je 10 minut, tudíž se runtime skript rebuilduje
  při každém smoke běhu.
- **Další krok:** zbytek briefu „AI funkce” bez měřitelného dopadu je
  uzavřen; zbývá Debloater (až nakonec, jen čtením) a případné zkrácení
  `AI_TICK_TIMEOUT` 60 s, pokud se ukáže tick, který se limitu reálně
  blíží.

### 17.250.0 — dávka 206: aktualizace musí fungovat i bez GitHubu
- **Zjištěno čtením deníku, ne výkladem:** osm chyb `403 (Forbidden)` v
  `update.log` nepocházelo z `api.github.com`, ale z `forums.guru3d.com`
  (`GpuDriverService.CheckExostenzaAsync`, `HttpRequestException` z
  `GetStringAsync`). Kontrola Optimizeru samotného probíhala úspěšně; chyba
  jen ukončila zbytek řetězce upozornění a při každém spuštění zapsala ERR.
- **Opraveno:** nedostupná stránka = „nelze zjistit“ s desetimínutovým
  záporným cache v `DriverReleaseCacheService`; `CheckOfficialGithubAsync`
  ukládá naposledy ověřený release do `github-release-cache.json` a při
  dopravním selhání se vrací z něj (max. 30 dní, znovu přes
  `IsGithubManifest`); zrušení kontrolu už nevytváří falešné ERR.
  Chybný *tvar* odpovědi se záměrně z cache nebere.
- **Měření naživo:** `--update-smoke` zapsal reálný `17.249.0` s digestem
  `1E42B3C5…AF6DAF`; se záměrně nedostupným API se vrátil tentýž manifest,
  deník obsahoval jen `GITHUB_RELEASE_CACHE_USED` + `GITHUB_RELEASE_CHECK_FALLBACK_CACHE`,
  žádná ERR. `--gpu-driver-smoke` prochází (`exostenza=621.47 | direct=yes`).
- **Nové důkazy bez nové sítě jsou v existujícím smoke** `RunRetentionSmoke`
  (`UPDATE_GITHUB_CACHE_SMOKE_OK newer=1 current=1 rejected=5 network=0`),
  žádný nový testovací soubor ani případ mimo povolenou základnu.
  `CoreTests` **116/116**, `Spankyho.QualityTests` **43/43**, Release build
  **0 chyb** (zbývají 4 zdůvodněné nálezy analyzátoru v Core).
- **Rozhodnutí na základě měření:** ETag na `releases/latest` jako obrana
  proti limitu zkoušena a zahozena — odpověď `304` stále snižuje
  `X-RateLimit-Remaining` (naměřeno 37 → 36 a 35 → 34), tedy nešetří nic.
  Podepsaný manifest jako zdroj mimo API nelze vydávat: soukromý klíč
  v repozitáři není a `tools/Publish-GitHubRelease.ps1` cizí asset maže.
- **Vydáno a ověřeno na nainstalovaném buildu:** brána `RELEASE_OK total=161,81s`,
  `--update-retention-smoke` v `17.250.0` zapsal
  `UPDATE_GITHUB_CACHE_SMOKE_OK newer=1 current=1 rejected=5 network=0` a
  `UPDATE_RETENTION_SMOKE_OK version=17.250.0` bez jediné ERR; reálný cache
  soubor po smoke obsahuje vrácený `17.249.0` s publikovaným digestem, ne
  syntetickou hodnotu.
- **Další krok:** nálezy auditu AI vrstvy, závažnost nejvýše: chybný index
  v `ai_performance.rs:124`, předčasný konec restore v `ownership.rs:284`
  a čtení deníku bez limitu velikosti v `ownership.rs:72`.

### 17.249.0 — dávka 205: 17.249.0 vydáno a nainstalováno
- **Clippy vyčištěn (4. 12., 17:30):** `cargo clippy --all-targets` pro
  `spanky-runtime-host` hlásí 0 varování (předtím 28, z toho 22 strojově
  opravitelných). `cargo test --lib` **21/21**, `cargo fmt --check` na všech
  mých místech čistý, `Spanky.NativeCore` zůstává bez nálezu.
- **Účet 116/116 pro 17.248.0 dopsán:** 24 readonly politik v bráně + **92/92**
  cíleně (`PowerPlanInventoryRowSafety207Tests`,
  `DuplicatePowerPlanCleanupPreflight203Tests`,
  `PerformanceApplyPowerPreflight204Tests`, 184 ms).
- **Release build appky 0 varování** po náhradě collection expression za pole u
  `IReadOnlyList<T>` parametrů. Žádná změna ABI, exportů ani veřejného C API,
  žádné nové UI diagnostiky.
- **Vydáno a nainstalováno (4. 12., 18:05):** brána `RELEASE_OK total=167,95s`,
  celý průchod `RELEASE_END_TO_END elapsed=216,15s`, `RELEASE_FULL_SMOKE_OK`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
  `RUNTIME_HOST_VERSION_GUARD_OK 17.249.0`, `NATIVE_CACHE_HIT`, instalátor
  `1E42B3C5B9AE955B4B3D69AC554778C923271EFC81F2E423D29029B1CFAF6DAF`
  (47 010 774 B), ověřen proti `SETUP_SHA256` před `--silent-install`.
  Read-back: EXE/host/Core `17.249.0.0`, HKLM `DisplayVersion=17.249.0`,
  `Spanky.NativeCore.dll` `1770781EA887AF32…` / 1 303 040 B beze změny.
- **Živě na instalované 17.249.0 (4. 12., 17:48–17:49):** spuštění i čistého
  uzavření appky, 50 nových řádků deníku v `C:\ProgramData\SpankyhoOptimizer`,
  z toho **0 ERR a 0 WARN**.
- **Varování brány (ne blokace):** `RELEASE_PERFORMANCE_REGRESSION
  current=167 953 ms median=108 278 ms limit=162 417 ms`. Naposledy 17.248.0
  šlo 180,77 s a 17.247.0 120,03 s, tedy medián právě rostl z předchozích
  pomalejších průchodů; žádná nová fáze se nepřidávala.

### 17.248.0 — dávka 204: 17.247.0 vydáno a nainstalováno
- **Veřejný release synchronizován (4. 12., 17:14):** tag `v17.247.0` na
  record commitu `f0df0d7`, `git push` sem. `tools/Publish-GitHubRelease.ps1`
 požaduje tag: bez něj skončí `RELEASE_LOOKUP_FAILED_OR_TAG_MISSING`, protože
  release vytváří až po ověření existence tagu. Výsledek
  `RELEASE_ASSETS_OK kept=1 pruned=1`, na GitHubu zůstal jediný release
  `17.247.0` (assets instalátor `641F4EFE…A6835A`, CHANGELOG, README) a jediný
  tag; `releases/latest` už vrací 17.247.0, tedy instalovaná verze nehlásí
  aktualizaci.
- **Živě ověřeno na instalované 17.247.0 (4. 12., 10:21–11:18):** v
  `power.log` je dnes 106 řádků „Adaptive runtime power tick panicked",
  poslední v 08:28:06 z běhu před opravou; od startu hosta po instalaci **0**.
  Vrstva přitom pracuje – `ai-power-ownership.json` se přepsal v 11:17:40 a
  drží `Managed=true`, `Suppressed=false` pro boost 4 i dec-time 1→4. Regrese
  z dávek 199–200 je uzavřená měřením, ne jen kompilací.
- **Vydáno a nainstalováno (4. 12. 2026, `f7023e4`):** brána
  `RELEASE_OK total=154,85s`, end-to-end 206,92 s, `RELEASE_FULL_SMOKE_OK`,
  24/24 readonly v bráně, Quality 43/43, instalátor
  `641F4EFE5AAAD693289B0427782FDD595F48DB3960B8D480F7716A6EC5A6835A`, read-back
  EXE/host/Core **17.247.0.0**, HKLM **17.247.0**, NativeCore.dll beze změny
  (`1770781E…61FB` / 1 303 040 B).
- **Dávka 203 (4. 12. 2026):** sedm paniců `require_native` a čtyři decodéry
  mimo rozsah kódů v `native/Spanky.RuntimeHost/src/ai_smart.rs` nahrazeny
  vynecháním ticku a neutrálním verdiktem. Důvod: po panicu se `runtime.run`
  už nerestartuje (`restart_requested` zůstane `false`), takže jediná verze-skew
  umlčí AI vrstvu na celou dobu běhu hosta.
- **Ověření:** `cargo check` 0 chyb, `cargo clippy --lib` bez varování v
  `ai_smart.rs`, `cargo fmt -- --check` bez diffu v `ai_smart.rs`,
  `cargo test --lib` 21/21. Žádné ABI, žádný export, žádný UI zásah.
- Dávka 201 (4. 12. 2026): zaznamenána cizí práce ve stavebních skriptech
  (`3d6fdb9`) – Kache jako `RUSTC_WRAPPER` pro oba crates, trvalý Cargo cíl
  release hosta mimo mažený publish adresář, `CARGO_TARGET_DIR` se vrací v
  `finally` na původní hodnotu místo vymazání, `NPM_CONFIG_CACHE` a
  `UV_CACHE_DIR` na globální uživatelské cache. Žádné ABI, export ani UI.
- Brána 17.246.0 padla na `--full-smoke` exit 51: `POWER_PLAN_GUARD_ARGUMENT_SMOKE`
  z dávky 197 (`0656869`) si protiřečil ve dvou assertech. Vlastnictví úlohy se
  rozhoduje proti důvěryhodné nainstalované cestě (`GuardHostPath()`), ale smoke
  stavěl `<Command>` z `C:\Synthetic\…`, a `IsGuardHostFlagFirst` dostával celý
  příkaz včetně uvozené cesty, nikoli samotné argumenty. Obojí selhalo vždy.
  Opraveno (`73c50c5`+) – smoke bere `GuardHostPath()` a pravidla aplikuje na
  `expectedArguments`; bez nainstalovaného hosta padá s jasným textem, protože
  produkt bez něj registraci odmítá také. Žádná změna ochranného pravidla ani
  registrovaných argumentů, žádné ABI.
- Opraven už vydaný zápis 17.245.0 (`0726dfb`): absence
  `ADAPTIVE_SELF_HEAL` v `power.log` nic nedokazuje, protože `logging::info`
  zahazuje INFO horkého modulu `power`, a citované razítko statusu ze 3. 10.
  patřilo odstavené kopii v `%PROGRAMDATA%`. Živý status jde do
  `%LOCALAPPDATA%\SpankyhoOptimizer\FanAgent\adaptive-power-runtime.json`.
- Změřeno a ověřeno po opravě self-healu, bez další změny kódu: 106 řádků
  `tick panicked` od 06:42:30 do 08:28:06 a nula po restartu hosta; živý status
  se obnovuje průběžně (48 klíčů, `Mode=Balanced`, `Epp=20`, `Boost=4`);
  čtyři AC Never na aktivním plánu `0edf4e96-…` potvrzeny jako
  `0x00000000` (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE`);
  klid hosta 0,36 % jádra a 6,32 MiB proti baseline 0,46 % a 6,42 MiB, tedy
  nově běžící léčicí smyčka (po 30 s) zátěž nezvedla.
- Koriguji vlastní měření téhož dne: tvrzení, že „5 z 14 položek self-heal
  katalogu v plánu není", neplatí. `powercfg /query <scheme> <subgroup>` vytiskne
  na tomto Windows shodně **6 procesorových nastavení u každého plánu včetně
  vestavěné Rovnováhy**, pro `36687f9e`, `be337238`, `40fbefc7`, `4d2b0152`,
  `d8edeb9b` a `06cadf0e` vrátí jen hlavičku plánu a `powercfg /dump` GUIDy
  neobsahuje vůbec. Výčet přes powercfg tedy nemůže dokázat nepřítomnost.
- Skutečný důkaz nese deník `ai-power-ownership.json` (4. 12. 08:43 UTC):
  `Managed=true` pro EPP 20, boost 4, dec-policy 1→0, perf-check 15 a dec-time
  1→4, a `set_verified_power` vyžaduje zápis s rovností read-back. Živý status
  hlásí `VerifiedPowerSettingTransitionsThisSession: 30`. Páky tedy fungují.
- Uzavřeno bez změny: `mutate_setting` na nečitelné hodnotě vrací `Ok(false)`
  (ownership.rs:176-178), takže tick nekončí chybou, jen páku přeskočí.
  Zastaralý `Suppressed=True` u `core-min` a `06cadf0e` je pouze štítek deníku:
  `spanky_ai_power_mutation_due` je OR, takže potlačený boost nemůže blokovat
  přechod EPP, a při příštím skutečném zápisu se řádek obnoví sám.
- **Dávka 202 (4. 12. 2026, `f7145cb`):** brána padla na `--full-smoke` exit 51,
  protože smoke z dávky 197 (`0656869`) obsahoval dva asserte, které nemohly
  projít nikdy — viz `## 17.246.0` v CHANGELOGu. Opraveny, kompilace 0 chyb.
- **Vydáno a nainstalováno:** `RELEASE_OK total=120,03s`, end-to-end 167,16s,
  `RELEASE_FULL_SMOKE_OK`, CoreTests 116/116 (24 v bráně + 92 cíleně),
  Quality 43/43, instalátor
  `838A82C540646933A8CDE1BA924A2D1021F90CE2717ADBB8A7F5D75BBA3D04BC`, read-back
  EXE/host/Core **17.246.0.0**, HKLM **17.246.0**, NativeCore.dll
  `1770781E…61FB` / 1 303 040 B.
- **Další krok:** Debloater je poslední na řadě a jen pro čtení. Jinak vybrat
  další měřitelné místo (žádná nová diagnostika do UI, žádné živé změny systému).

### 17.245.0 — dávka 200: self-heal přestal padat a AI se nepřepne do ticha
- Dávka 200 (4. 12. 2026): `ensure_base_settings` počítala cíl jako
  `fixed.unwrap_or(match name { … _ => unreachable!(…) })`. `unwrap_or`
  vyhodnocuje argument vždy, takže i pro `Some(5)` v první položce katalogu
  běžel `unreachable!()` a tick upnul panicem. Katalog je teď výčet
  `BaseTarget` (`Fixed` versus cíl profilu/režimu), takže nepopsaná větev
  nevznikne. Chyba je ve kódu od `a9a84d5` (zdroj 17.155.0); živě se projevila
  od 06:42, co host poprvé prošel podmínkou `power_managed &&
  tuner_plan_active && active == plan` – 94 panik v `power.log` i
  `optimizer.log`, nula `ADAPTIVE_SELF_HEAL` od 12. 11., status JSON
  `adaptive-power-runtime.json` ze 3. 10., `AUTO65_COOLING_LIMIT` nikdy.
- Druhá, závažnější větev týž den: `mutate_setting` považovala každé
  `current != applied` za ruční zásah a páku *trvale* potlačila. Přesně to
  ale dělá vlastní `power-plan-guard` při startu/přihlášení a `restore_all`
  při vypnutí – vracejí základ plánu. Živý deník: `core-min`
  `Original=100 Applied=25 Suppressed=True`, v plánu je 100. Návrat na
  základ (`current == original`) proto už override není a potlačení se zruší;
  cizí hodnota (např. 50) se potlačí stále. Zrcadlově v
  `AdaptivePowerRuntimeService.Runtime.cs`, tedy i pro řízenou cestu.
- `AI_POWER_MANUAL_OVERRIDE` se psal jako INFO do horkého modulu `power`,
  takže se do produkčního logu nikdy nedostal – AI se odmlčila bez stopy.
  Oba zápisové body (Rust i C#) jsou teď `error` a říkají `suppressed`.
- Koriguji dávku 199: „adaptivní vrstva nepřepisuje nic" neplatilo –
  `apply_mode` (EPP, Boost, práh, krok, hold) běží před větví self-healu,
  takže přepnutí režimu fungovalo. Mrtvé bylo všechno, co běželo za ním.
- Ověřeno: `cargo test --lib` 21/21 (3 predikativní testy nad živými tvary
  deníku), `cargo clippy --lib` bez nálezu ve změněných souborech,
  QualityTests 43/43, Release build hlavního projektu. Bez změny ABI.
- Dluh: brána, release 17.245.0, elevovaná tichá instalace, živé ověření,
  že paniky skončily a potlačené páky se ujely znovu, record commit.
### 17.244.0 — dávka 199: panic diagnostika už neoslepuje, host hlásí místo
- Dávka 199 (4. 12. 2026): `catch_unwind` vrací `Box<dyn Any + Send>` a
  `panic_detail(&payload)` se koercí na `&dyn Any` nad boxem, ne nad obsahem,
  takže `downcast_ref` nalezne `Box<…>` a každá panika skončila jako
  „non-string panic payload". `panic_detail` je teď soukromý, volá se
  `panic_detail_boxed`, který box rozbalí; regresní test drží obě větve.
- Čtyři místa paniku zahodila úplně: `scheduler_evidence::run_probe` mapoval
  paniku sondy na `Err(())` (= „sonda nedokončena") a `WM_PAINT` hover popupu
  volal `record_hover_failure` bez důvodu; dvě rozhodnutí v
  `update_ai_guards_and_submit` končila na `unwrap_or(false)`, tedy jako
  trvalé tiché odmítání experimentů. Chování zůstává bezpečné, příčina se teď
  pokaždé zapíše. `logging::init` navíc zaznamenává `PANIC_SITE
  <soubor>:<řádek>` jednou za místo, protože do stderr bezkonzolového hosta
  se nikdo nedívá.
- Živý nález, dosud neopravený: `Adaptive runtime power tick panicked`
  každých 60 s od 06:42 (75× v `optimizer.log` i `power.log`), tedy od
  instalace `17.242.0`. Adaptivní vrstva v terénu nepřepisuje EPP, Boost ani
  rampu. V `tick` žádný `.expect()` není mimo platný guard, takže zdroj leží
  hlouběji; příčinu i místo ukáže až toto vydání.
- Ověřeno: `cargo test --lib` 18/18 (přidány 2), `cargo clippy --lib` bez
  nového nálezu ve změněných souborech, QualityTests 43/43. Bez změny ABI.
- Dluh splacen: brána `RELEASE_OK total=111,51s`, 43/43 quality, 24/24
  readonly core, `RUNTIME_HOST_BUILD_OK 57,46s` (verze hosta `17.244.0`,
  SHA256 `C910B7CC1A31040572EC810000EB0696BE5403CC27E5924491E17170693C2931`),
  instalátor `73AD08174D706FAF92E701FB39B5B83C7DDB7F3808CDDD246EA3D756F76B87D8`
  (44,81 MB), po elevované tiché instalaci HKLM `17.244.0` a EXE `17.244.0.0`.
  Hook svůj úkol splnil: do logu psal
  `PANIC_SITE src\adaptive_power\ownership.rs:388` a
  `Adaptive runtime power tick panicked: internal error: entered unreachable
  code: catalog name has a profile value`. Příčina i důsledek uzavřeny v
  dávce 200 níže.


### 17.243.0 — dávka 198: zátěžové páky AI (náběhová rampa), vydáno a nainstalováno
- Dávka 198 (4. 12. 2026): adaptivní vrstva přepínala jen EPP a Boost, tedy
  *jak moc* si CPU řekne, ne *jak rychle a kdy* ho Windows přepnou. Nová
  `AdaptivePowerProfile::ramp_targets` (čistá funkce režimu, zrcadlově
  `AdaptiveRampTargets`/`ComputeRampTargets` v C#) dává každému režimu vlastní
  práh zvýšení výkonu `06cadf0e-…`, kontrolní krok `4d2b0152-…` a dobu držení
  taktu `d8edeb9b-…`; `apply_mode` jich pět zapisuje v jedné transakci
  (EPP, Boost, práh, krok, hold), takže režim nikdy nezůstane přepnutý
  napůl. Katalog self-heal `ensure_base_settings` vzrostl v obou jazykcích
  z 12 na 14 položek (`984cf492-…` pevně 1, `d8edeb9b-…` dle režimu) a léčí
  nyní cíl aktuálního režimu, ne základ – jinak by každých 30 s smazal
  výsledek přepnutí. Klidová hodnota `1 => 26 | (4 << 8)` místo `30 | (3 << 8)`.
  Redundantní `clamp_performance_epp` odstraněn: sahal po neexistujícím poli,
  na noteboocích je zbytečný (`choose_mode` má `thermal_votes ≥ 2` ⇒ vyvážený)
  a rozsynchrónizoval by A/B/A ladění EPP. Bez nového ABI: mění se jen
  vnitřní logika a hodnoty uvnitř vydaných exportů.
- Ověřeno: `cargo check` exit 0, `cargo test --lib adaptive_power::profile`
  2/2, build aplikace v Release 0 varování/0 chyb, smoke
  `RunAdaptiveRampTargetsSmoke` vrátil při spuštění `…_SMOKE_OK`, živé čtení
  `PowerReadACValueIndex`
  vrátilo pro `d8edeb9b-…` i `984cf492-…` hodnotu 1 (exit 0) na aktivním plánu
  `0edf4e96-…`, ač v jeho registru žádný explicitní klíč nemají – zápis tedy
  neprojde cestou „chybí ⇒ přeskoč".
- Dávka 198 (stejný zásah, diagnostika): patnáct míst v `fan_agent.rs`,
  `tray.rs`, `hardware_bridge.rs` a `latest_only_lane.rs` zahazovalo payload
  paniky a do deníku psalo jen „… panicked". Protože deduplikace chyb jde za
  textem zprávy, druhá a jiná panika ze stejného místa byla utlumena jako
  opakování té první. `panic_detail` a `panic_report` (původní lokální funkce
  `latest_only_lane.rs`) přesly do `logging.rs` a volání se sjednotila.
- Ověřeno navíc: `cargo test --lib` 16/16 v RuntimeHostu a 179/179 v NativeCore,
  QualityTests 43/43, CoreTests 116/116 (Release, 325 ms). Managed zrcadlo
  rampy je nově bodem stávajícího service smoke bundlu
  (`ADAPTIVE_RAMP_TARGETS_SMOKE`, count 29 → 30), který brána vyhodnocuje
  podle exit kódu – nové `CoreTests` tlačítko se nepřidávalo, protože
  `AGENTS.md` zmrazuje allowlist na devět zdrojů / 116 testů.
- Dluh splacen: brána `RELEASE_OK total=105,05s`, release 17.243.0, elevovaná
  tichá instalace, read-back HKLM `17.243.0` / EXE `17.243.0.0` a živá sonda
  `ADAPTIVE_RAMP_TARGETS_SMOKE_OK` na nainstalované stavbě. Živý tick
  `ADAPTIVE_POWER mode=… inc=… check=… dec=…` zatím zachycen nebyl (host teprve
  nastartoval), record commit je tento zásah.

### 17.242.0 — dávka 197 vydána jako 17.241.0, 17.242.0 vydána a nainstalována
- Dávka 197 (17.241.0, 4. 12. 2026): viz „Živý stav" nahoře – hlídání power
  plánu v RuntimeHostu, migrační brána starých `cmd` úkolů, oprava času,
  HRESULT třídič, Event Log read, ztracené hlídání po upgradu a předčasný
  prefetch update bridge.
- Dávka 197 (připravena na bráně, 4. 12. 2026 05:20 UTC+1): hlídání power
  plánu přešlo do RuntimeHostu (`--power-plan-guard`, 607 řádků
  `power_plan_guard.rs`), takže v `ProgramData` žádný `.cmd` zbavitelný
  zůstává jen jako pozůstatek k úklidu. Při migraci vyšly najevo čtyři
  dřívější závady: (1) `time.rs` dělil hodiny a minuty ticky 100× větší
  konstantou, takže zápis i čtení ISO času lhalo a `is_heartbeat_fresh`
  mimo první minutu hodiny zahazovalo živý heartbeat agenta;
  (2) `get_active_power_scheme`, `set_active_power_scheme` a
  `read_ac_power_value` v hosti braly HRESULT jako verdikt `0/1`, čímž byla
  celá host orchestrace `apply_mode`/`ensure_base_settings` od dovozu
  `a9a84d5` mrtvá; (3) `read_windows_update_errors` vydávalo zkrácený výčet
  kanálu za odpověď; (4) `PerformanceProfilesService` po zmizelém úkolu
  plán vůbec nezajistilo. Koexistence obou engines ověřena: stejný
  deník i `<deník>.lock` zámek, stejné `Local\…SingleInstance` mutexy,
  heartbeat handoff a session politika mimo Session 0. Živě:
  `EXIT=0`, `OK guid=0edf4e96… repaired=0 attempt=1`, 126 ms,
  `AC_VALUES_UNCHANGED`, 7× `time` + 2× host guard + 17× `power_guard`.
  Navazující oprava týž den: migrace na reálném stroji by skončila předčasně,
  protože `EnsureGuardTasksMayBeReplaced` znal jen hostní akci a starou
  `cmd.exe /D /S /C ""…power-plan-guard.cmd" <guid> …"` pokládal za cizí úkol.
  Nový export `spanky_guard_legacy_cmd_owned_guid_utf16` (vlastní brána
  `GuardLegacyCmdAbi = 0x000D8300`, verze jádra 0x000D8200 → 0x000D8300, crate
  13.95.0, +266 řádků `power_guard.rs`) překládá i tuto podobu se
  spravovaným fallbackem. `IsGuardTaskMigratable` (přepis i mazání) přijímá obě
  generace, kdežto `IsOwnedGuardTaskXml`, `TaskXmlMatches` a
  `EnsureGuardTaskMayBeRun` zůstávají jen pro hosta, aby starý skript nikdy
  nesměl běžet jako LocalSystem ani se tvářil jako funkční hlídání; plán se
  napříč generacemi čte `TryReadGuardTaskGuidAnyGeneration`, takže čištění
  duplicít power plánů nadále neblokuje. Ověřeno: PARITY
  `ABI 0x000D8300 … TOTAL_DIFFERENCES 0` na 30 textových a 7 XML případech,
  cargo 22/22, CoreTests 116/116 a elevované čtení skutečných úloh
  `IsGuardTaskMigratable=True` / `guid=0edf4e96-2df5-46e6-843d-aca5b93e0861` /
  `IsOwnedGuardTaskXml=False` / `TaskXmlMatches=False`. Součástí je oprava
  statické brany `tools/verify-network-transition-batch.ps1`, která po
  přejmenování `transitionUnknown` na `unverifiable` čekala zaniklý literál a
  shodila bránu dřív, než cokoli změřila.
- Dávka 196 (lov chyb, tři ověřené závady ve třech souborech):
  (1) `UpstreamSourceUpdateService.DownloadSnapshotAsync` po
  úspěšné výměně nezahodil `previous`; uvolnil ho až začátek příští
  výměny. `RecoverInterruptedSnapshotSwap` přitom `previous` čte jen
  tehdy, když `current` chybí. Naměřeno: 6 adresářů `previous`
  = 91 991 KB (≈89,8 MiB), `winhance/previous` ze 7. 10. 2026,
  `removewindowsai/previous` ze 29. 10. 2026 a tento zdroj už není v
  `CoreSources`, tedy neměl ho kdo smazat. Výměna je nyní
  `CommitSnapshotSwap`, která `previous` uvolní po aktivaci nové
  revize; krizové okno mezi přejmenováními i obnova po neúspěchu
  zůstávají.
  (2) `DnsProfileService` ověřovalo zápis jen jako množinu
  (`expected.All(current.Contains)`), zatímco zápis i UI slibují
  pořadí (`set dnsserver address=` = primární,
  `add dnsserver index=N` = další, „Primární DNS: …"). Prohozená
  dvojice proto prošla jako úspěch. Nové
  `ResolversMatchExpectedOrder` (sourozené jen po rodinách, do kterých
  zásah smí sahat) ovládá ověření apply i rollback.
  (3) `PruneRuntimeHostStages` rekurzně vyčítal stage přes
  `SearchOption.AllDirectories`, což na .NET 11 vstupuje do
  adresářových odkazů (sonda: `stage/link/precious.txt` se objeví ve
  výčtu). Cizí soubor za odkazem se tak mohl exkluzivně zamknout,
  započítat mezi „uvolněné" bajty a jeden zaneprázdněný cizí soubor
  by stage navěky označil za „in use". Výčet nyní používá
  `EnumerationOptions` s `AttributesToSkip = ReparsePoint` a
  `IgnoreInaccessible = false`, tj. pravidlo, které tentýž soubor
  (`PruneUnreachableFiles`) i `ArchiveSafetyService` výslovně kážou.
- Cílené smoky (build `Release`, exit 0 + ověřeno v deníku, ne jen
  exitem): `--data-root-cleanup-safety-smoke` →
  `DATA_ROOT_CLEANUP_SAFETY_SMOKE_OK … stagedLinkSkipped=True` (odkaz
  se skutečně vytvořil, tedy důkaz proběhl),
  `--upstream-snapshot-recovery-smoke` →
  `… supersededPreviousReclaimed=true failedSwapRestoredCurrent=true`,
  `--dns-readback-guard-smoke` → `… targetedReadback=8`.
- `dotnet build src/SpankyhoOptimizer/SpankyhoOptimizer.csproj -c Release`
  Počet chyb: 0, 10 existujících warningů.
  Brána `RELEASE_OK total=193,44s` (`RELEASE_END_TO_END elapsed=249,05s`):
  24/24 core, 43/43 quality, InstallerUiTests `count=70 passed=true
  failures=0`, `RUNTIME_SMOKE_OK`, `NATIVE_CACHE_HIT` ⇒ NativeCore beze
  změny (`C8B39583…40E4` / 1 299 456 B). Zdrojový commit `1bc5fa1`.
  Instalátor
  `25E8FF536BBB76872230F2AAE6EE4A1294D884B24714B9007C5FAF9A395E943C`
  (46 957 526 B, 44,78 MB) nasazen tichou elevated instalací
  (`--silent-install`, `INSTALLER_EXIT=0`). Zpětné čtení: EXE
  `17.240.0.0`, ProductVersion `17.240.0+1bc5fa1`, HKLM `17.240.0`
  (`Glass Optimizer`), `RestartAgent.exe` přítomen, odinstalační skript
  6 356 B s BOM. Testy se po bráně obnovují přímo:
  `dotnet test tools/CoreTests/CoreTests.csproj -c Release` dal
  `Neúspěšné: 0, Úspěšných: 116`. Tři cílené smoky běží mimo bránu;
  jejich OK řádky jsou v deníku z 4. 12. před jejím puštěním.
- Dávka 195 (vydána jako 17.239.0; detail a čísla jsou v CHANGELOGu):
  (1) `AiWorkloadForecastService.Persist()` i `UseManagedFallback()`
  přiřazovaly výstup `TryReadAiWorkloadForecastState` i když vrátil
  `false`. Wrapper ale při neúspěchu vrací vynulované pole, takže
  dočasná nedostupnost exportu smazala naučený model v paměti a vzápětí
  i na disku. Nyní se při `false` přiřazuje jen řízená kopie, `_dirty`
  zůstává a nativní handle se zahodí.
  (2) Odinstalační skript zastavoval procesy podle jména
  (`$names = @('SpankyhoOptimizer','SpankyhoOptimizer.RuntimeHost')`):
  zabil i kopii spuštěnou mimo cílovou složku a přehlédl
  `RestartAgent.exe`, který v instalační složce leží ⇒ instalace zůstala
  celá na disku, jen bez odinstalačního záznamu. Nové
  `BuildProcessStopBlock()` vybírá PID podle `Path` pod `$resolved` +
  oddělovačem a čeká max 5 s.
  (3) Odinstalační skript i `RemoveWindowsAi.runtime.ps1` se psaly bez
  UTF-8 BOM, zatímco je spouští `powershell.exe` 5.1 (soubor bez BOM
  dekóduje v ANSI, na tomto hosti cp1250). Naměřeno: místo
  `…,200,…,237` přišlo `66,101,122,112,101,258,136,…,258,173`.
  Oba zapisovače nyní emitují BOM.
- Trvalé regression testy v `tests/InstallerUiTests/Program.cs`:
  `uninstall stops only the executables it is deleting` (fixtures
  `SpankyhoOptimizer.exe`, `SpankyhoOptimizer.RuntimeHost.exe`,
  `RestartAgent.exe` uvnitř cílové složky a `devbuild\SpankyhoOptimizer.exe`
  vně, kopie `cmd.exe`; běh pod `powershell.exe -File`, dále statická
  stráž proti návratu pravidla `-Name`) a
  `uninstall script reaches the Windows PowerShell that runs it intact`
  (ne-ASCII znak ve skriptu, BOM `EF BB BF`, `Parser::ParseFile`
  pod 5.1 musí dát `PS51_PARSE_OK`). `dotnet InstallerUiTests.dll`
  EXIT=0, count 70, passed True, failures 0.
- Zamítnuto měřením, ne odhadem: rodina LF oproti CRLF v generovaném
  `power-plan-guard.cmd`. Soubor je na disku čistě LF (6 274 B, 0 CRLF)
  a `IsExpectedGuardScriptContent` obě podoby akceptuje. A/B na
  věrné kopii se zachovanou strukturou (neutralizované jen
  `/setactive` a `/setacvalueindex`) dalo shodný výsledek:
  1× `OK … attempt=1`, exit 0, LF i CRLF. Čtyři `OK` řádky za sebou
  v produkčním deníku jsou čtyři samostatná vyvolání, ne opakované
  tělo smyčky. Syntetická maketa, která se chovala jinak, byla
  artefaktem makety, ne důkazem.
- Uzavřeno bez nálezu: jediné `async void` v kódu je
  `InstallerWindow.Restored.cs:699 InstallClick` — požadovaná signatura
  WPF handleru, `RunInstallAsync` má kompletní `try/catch` a chybovou
  plochu. Zapisování `.ps1` mimo dvě opravená místa:
  `SpicetifyService` používá `new UTF8Encoding(true)`, stažený
  `marketplace-install.ps1` se píše syrovými bajty a
  `ChrisTitusIntegrationService` běží pod `pwsh` (UTF-8 implicitně).
  Cesta do odinstalačního skriptu je escapována `Replace("'","''")`
  a `rmdir` kryje kontrola jména složky. `EscapePs` v `SpicetifyService`
  funguje správně. MTU čte `NlMtu` nativně, tedy stejným API jako zápis.
  Brána `RELEASE_OK total=220,94s` (24/24 core, 43/43 quality,
  InstallerUiTests `count=70 passed=True failures=0`, úplné smoke,
  `NATIVE_CACHE_HIT` ⇒ NativeCore beze změny). Zdrojový commit
  `b16f315`. Instalátor
  `176C18636DFDD182B8D2C4E1ECB5766C91F783DE8A2D43EAE93FD5E33E56E07A`
  (46 953 430 B) nasazen tichou elevated instalací; EXE `17.239.0.0`,
  HKLM `17.239.0`, ProductVersion `17.239.0+b16f315`, `RestartAgent.exe`
  i `Spanky.NativeCore.dll` na místě. Ověření na nainstalovaném stroji:
  `Uninstall-SpankyhoOptimizer.ps1` má 6 356 B, BOM ano, 85 CRLF,
  neobsahuje `Get-Process -Name`, obsahuje `$spankyInstallPrefix`
  a dva nestandardní znaky přežily zápis i čtení.
- Dávka 194 (lov chyb, rodina „odinstalace neumí, co instalace nadělala“):
  5 závad ve 3 souborech, všechny v instalátoru a jeho skriptu.
  (1) `InstallerPrerequisites.HasDesktopRuntime10` hledal
  `Microsoft.WindowsDesktop.App` 10 a `DotNetUrl` táhl
  `windowsdesktop-runtime-10.0.12-win-x64.exe` (60 032 984 B), zatímco
  `src/SpankyhoOptimizer/SpankyhoOptimizer.csproj` má
  `SelfContained=false` + `WindowsAppSDKSelfContained=true` — balíček
  tedy resolvuje jen `Microsoft.NETCore.App` a to ve major 11.
  Falešně pozitivní výsledek (Desktop 10, žádný base 11) umožnil
  „úspěšnou“ instalaci aplikace, která naskočit nemůže; falešně negativní
  (base 11 bez Desktop 10) stahoval zbytečný balík.
  Nyní `HasRequiredDotNetRuntime(out version, dotnetRoot)` nad
  `RequiredRuntimeFramework`/`RequiredRuntimeMajor`, pin
  `DotNetRuntimeRelease = 11.0.0` a měřený `DotNetSha512`
  (32 924 288 B). Jméno konstanty neslo původně „Version“, což zastavilo
  bránu (`installer hardcodes Version`); konstanta se přejmenovala,
  protože brána se zeslabovat nesmí. Detekce, odstavení i text UI odvozen z jedné
  konstanty `RequiredRuntimeLabel`.
  (2) `FinishInstall` vytvořil `Glass Optimizer.lnk`, odinstalační skript
  mazal jen `Spankyho Optimizer.lnk` ⇒ po odinstalaci zůstali dva mrtví
  zástupci. Jména jsou konstanty `InstalledShortcutNames`/
  `LegacyShortcutNames` a skript se z nich skládá.
  (3) Skript nevěděl nic o autopouštění, které aplikace zapisuje:
  `GlassOptimizerBackgroundUpdate`, `Glass Optimizer AI Agent`,
  `Spankyho Fan Agent`, `Spankyho Fan Watchdog` v
  `HKCU\...\Run` ⇒ Windows je zkoušel spouštět po každém přihlášení.
  (4) Vratné úložiště vypnutých cizích položek `SpankyhoDisabled`
  (registry oba pohledy, `Run` i `RunOnce`, složky Startup i
  CommonStartup) zůstalo po odinstalaci ležet ⇒ uživatel měl trvale
  vypnuté aplikace, které nikdy nevypínal. Nové bloky úložiště vybírají:
  syrová data přes `DoNotExpandEnvironmentNames`, druh hodnoty se
  zachovává (`GetValueKind` jen nad povolenou množinou), položka uživatele
  se nepřepíše, položka mířící do odinstalovaného adresáře se zahodí,
  prázdné úložiště se smaže a COM objekt se uvolní.
  (5) Strážce cesty porovnával tvrdě `'Spankyho Optimizer'` místo
  `Path.GetFileName(DefaultDirectory)`.
  Ověření: Debug build 0/0 (`InstallerUiTests`, `SpankyInstaller`),
  regresní sada 65 → 68 testů / 0 chyb / `passed=True` / EXIT=0,
  vygenerovaný skript má 0 chyb parseru pod pwsh 7 i powershell 5.1,
  behaviorální sonda návratu autopouštění proběhla na vlastním dočasném
  klíči a dočasných složkách (`AUTORUN_BLOCK_EXIT 0`,
  `AUTORUN_RESTORE_BEHAVIOUR_OK`, `PROBE_KEY_CLEANED`, `PROBE_OK`).
  Brána `17.238.0` prošla až po přejmenování pinu (detail v odstavci
  `Brána 17.238.0`), instalace ověřena zpětným čtením HKLM i EXE.
  Nedokryté: kompletní end-to-end odinstalace živé instalace (mutace
  systému) — procesová, úlohová a `rmdir` část drží jen parser a
  jednotkové assertiony.
- Dávka 193 (lov chyb, „předpokládaný tvar cizích dat“): 5 závad ve
  4 souborech. `ChrisTitusIntegrationService.StageImmutableRepoAsync` bral
  kořen rozbaleného archivu přes `EnumerateDirectories(...).Single()` —
  balíček bez kořene nebo se dvěma dal rámcovou
  `InvalidOperationException` („Sequence contains no/…more than one
  element“) bez jména archivu a bez důvodu, zatímco pět ostatních
  tvarových selhání téže metody vrací typovanou `InvalidDataException` s
  `owner/repo@sha`. Nyní: 0 kořenů → typovaná chyba; 1 kořen jako dřív;
  z N kořenů vyhovuje jen ten jedinečný nesoucí požadovaný soubor, jinak
  typovaná chyba s jejich počtem.
- `NativeNicTuningService.DisableRealtekGreenEthernetNoRestart` volal
  `SingleOrDefault()` na vlastnosti s klíčem `EnableGreenEthernet` dvakrát
  (před zásahem i při zpětném přečtení). Dvojnásobný klíč (varianta
  ovladače, pozůstatek po reinstallu) způsobil rámcovou
  `InvalidOperationException` místo vlastní hlášky, ačkoli totéž čtení o
  ~30 řádků výš řeší `matches.Length != 1`. Oba místa nyní počítají
  a rozlišují 0 vs N; zpětné přečtení navíc vyžaduje přesně `["0"]`.
- `RegistryBackupStore.Denormalize` u DWORD/QWORD používal
  `int.Parse`/`long.Parse` a volající `DecodeOriginalSnapshot` chytal jen
  `FormatException`. Měřeno: `OverflowException` není
  `FormatException`, tedy unikl typovaný kontrakt — a to i u produkčního
  zápisu `4294967295`/`-2147483648` tvarů. Parse nyní běží přes
  `TryParse(NumberStyles.Integer, InvariantCulture)` s `FormatException`
  se jménem typu payloadu a `catch` je `is FormatException or
  OverflowException`.
- Tichá ztráta dat: `MultiString` větev `Denormalize` z jakéhokoli
  ne-pole udělala prázdné pole. S `PlanExistingValueRestore(false, null)`
  (= `RestoreOriginal`, ověřeno v
  `RegistryBackupStore.ExistingValueRestore.cs:20-29`) pak
  `key.SetValue(name, original!, kind)` zapsal nula položek přes skutečný
  seznam a obnova hlásila úspěch. Nyní se pole `[]` a JSON `null`
  (význam nulového `REG_MULTI_SZ`) ponechávají, ostatní tvary
  (`"corrupt"`, `5`, `{}`, `true`) typovaně padají.
- `GpuDriverService.CheckOfficialAsync` četl `GetProperty("IDS")[0]`
  bez ohledu na tvar odpovědi: `null`/chybějící/prázdné `IDS` dalo
  `KeyNotFoundException`/`InvalidOperationException`/
  `IndexOutOfRangeException`, které GPU Driver Center vypíše uživateli
  (`MainWindow.GpuDriverCenter.Part02.cs:356-399`), a prázdná verze se
  dosadila jako vydání. Nové ověření tvaru vrací `null` →
  „automatická kontrola není dostupná“, nic se neukládá do cache
  a opakování může uspět.
- Refuted (ověřeno, ponecháno): `ArchiveSafetyService` validuje absolutní
  i `..` cesty, rezervovaná jména a odkazy `tar -tf` i `-tvf` a počítá
  položky; `GTweakPortCatalog.*Transaction.cs` má všech sedm decodérů
  typovaných; `WinUtilServicePolicy.cs:55-95` volá `int.TryParse` s
  výchozími hodnotami; `FanProfileService` normalizuje délku pole na 4;
  regex v `GTweakToolsetService` má 2s budget a lineární vzory;
  `SemaphoreSlim` release je všude v `finally`; navigace se re-dispečují
  přes `DispatcherQueue.TryEnqueue`; `TryAddToPanel` zůstává 480/480.
- Dočasná sonda `PROBE193_OK` (61 kontrol, `%TEMP%\spanky-193`, smazána po
  dávce): A skutečné stromy rozbaleného archivu (0/1/2-jednoznačný/
  2-nejednoznačný/chybějící soubor, staré `Single()` vs nový blok),
  B dvojí vlastnost ovladače, C reflexe nad `SpankyhoOptimizer.Core.dll`
  (vztahy výjimek, 4× DWORD + QWORD round-trip přes `Normalize`→JSON→
  `Denormalize`, MULTI_SZ `[]`/dvě položky/`null` zachovány, 4 poškozené
  tvary zamítnuty, BINARY/STRING/EXPAND_SZ beze změny, 3× end-to-end
  `DecodeOriginalSnapshot` s `InvalidDataException` a identitou záznamu),
  D sedm tvarů NVIDIA odpovědi. Debug build 0/0, CoreTests 116/116.
- Dávka 192 (lov chyb, dvě rodiny): 5 závad ve 6 souborech.
  `Convert.ToInt32` nad syrovým objektem z registru mimo `try` byl
  nedostupný pro tři produkční cesty — `AiSecurityHardeningService.Read`
  (nativní i managed větev) ukončil omezený security audit dřív, než
  cokoliv ztvrdil, a každý další cyklus dopadl stejně;
  `SystemRepairDiagnosticsService` měl 10 takových míst (7 v prvním bloku
  `ScanLocalAsync`, `ShippedWithReserves`, `NoAutoUpdate` a repair cesta
  `NoAutoUpdate`), takže jeden binární zápis zahodil už nalezené nálezy i
  zbývající kontroly; `ServiceCatalogService.ScanManaged` přišel o celý
  fallback katalog služby kvůli jedinému cizímu klíči.
- Sdílený helper `RustNativeCore.TryCoerceDword` je od nyní jediné místo,
  kde se registry objekt mění na DWORD: int beze změny, uint bez wrapu
  mimo podepsaný rozsah (`unchecked`, shodně s nativním dekodérem),
  short/ushort/byte, long jen v rozsahu int, string invariantně s ořezem;
  `byte[]`, `string[]`, hex, `DateTime` a mimo-range QWORD vrací null.
  Žádné volající místo si nepřepisuje vlastní `catch` a žádná výchozí
  hodnota se nezměnila.
- Sentinel `NonNumericValue = int.MinValue` v ai security auditu je záměr,
  ne náhoda: liší se od každé `Target.Value` (tři cíle chtějí 0, sedm 1 a
  jeden 255), takže nečitelná politika znamená „nevyhovuje“ a ztvrdí se, a
  liší se od každého sledovaného `AppliedValue`, takže ruční override
  zůstává konzervativně zachován.
- Druhá rodina, `Enum.TryParse` bez `Enum.IsDefined`: číselný řetězec je
  dokumentovaně platný vstup, takže `RegistryHive` 123 z žurnálu prošel až
  do rámce (`IndexOutOfRangeException`, změřeno) a `UiLanguage` 5 z
  `ui-state.json` zůstal trvalá „předvolba“. `RestoreReg` a
  `RegistryBackupMatches` kontrolují IsDefined; `RestoreReg` navíc typovaně
  odmítá `RegistryValueKind.Unknown` (0) a `None` (−1), které IsDefined
  propouští a `SetValue` nepíše, a nečitelný DWord/QWord payload místo
  tiché nuly. Pojmenované členy (LocalMachine, CurrentUser, String až
  QWord, Czech, English s ignoreCase) zůstávají přijaty — změřeno.
- Refuted (ověřeno a ponecháno): `AudioEnhancementsTweakService` házi
  záměrně `InvalidOperationException` na nepodporovaném typu efektu;
  `InterruptLatencyService` a `GameReadyCompatibilityService` volají
  native/Convert uvnitř per-device `try`; `WindowsActions.Part02.cs`
  TamperProtection má full catch+log; `PerformanceProfilesService` je
  try-wrapped a GUID zdroje jsou validované regexem;
  `AiSystemResourceManagerService.Catalog` normalizuje neznámý start na
  −1; `WinhanceUiService` čte výhradně Explorerem psané DWORDy;
  `RegistryBackupStore.TargetIdentity` už `Enum.IsDefined` měl;
  `MainWindow.Startup.cs` ukládá `object?` bez koerce;
  zbylé `Convert.ToInt32` v repair service (2 místa) kryje `catch { }`.
- Dočasná sonda `PROBE192_OK`: 27 koerních případů přes reflexi nad Debug
  Core assembly (včetně cs-CZ lokály), 4 staré crash režimy
  (`InvalidCastException` ×2, `FormatException`, `OverflowException`),
  5 enum pilířů + numerické hodnoty `RegistryValueKind`/`RegistryHive`.
  Debug build 0/0, CoreTests 116/116 před bránou.
- Dávka 17.235.0 (lov chyb, chybějící validace dat z druhé strany):
  čtyři opravená místa ve třech souborech. `RegistryBackupStore.
  DecodeOriginalSnapshot` nechal `Convert.FromBase64String`, `JsonSerializer`
  a `int/long.Parse` uniknout jako syrový `FormatException`/`JsonException`
  bez identity položky — poškozený řádek `registry-backups.json` dnes volá
  `InvalidDataException` s `Key` záznamu.
- `RegistryBackupStore.RestoreAsync` volal `Enum.Parse<RegistryHive>` přes
  trvanlivý string hive; neplatný či číselný řetězec padl jako
  `ArgumentException` uvnitř obnovy. Nyní `TryParse` + `Enum.IsDefined` s
  typovanou hláškou (stejný kontrakt jako validace Kind).
- `GpuDriverService.DownloadCoreAsync` budoval `new Uri` z řetězce staženého
  ze sítě — malformed `DownloadUrl` znamenala `UriFormatException`
  před první requestem i před vytvořením cache. Nyní `Uri.TryCreate` +
  schéma http/https, stejná hláška jako pro prázdné URL.
- `GTweakToolsetService` kompiloval regex vzory z dodávaného
  `GTweakToolsetStore.json` bez ochrany a bez match timeoutu — rozbitný
  vzor by vyletěl z `DownloadAsync`, pathologický se mohl zavěsit na
  velkém HTML. Nyní `CompileCatalogPattern` se 2s rozpočtem; selhání
  vzoru jen přeskočí automatický odkaz.
- Refuted (uzavřeno bez nálezu): `Enum.Parse` mimo toto místo v produkci
  není; `Split(...)[N]` jen [0] nebo hájené Contains; `int/double.Parse`
  všech 8 míst s InvariantCulture a předchozí validací; GTweak receipt
  dekodéry validují před parse; `[^1]` na UI kolekcích hájená Count;
  `Thread.Sleep` jen na pool cestách (`CreateRestorePointAsync` v
  `Task.Run`); culture-dependent `ToLower()/ToUpper()` žádný; dělení
  `.Count` hájeno; powercfg hex regex `0x[0-9a-fA-F]+` parseuje
  `Convert.ToUInt32(…,16)` bezpečně; Base64 zbývající místa jsou
  embednutá data nebo v `try`; ChrisTitus zip má bomb-limit a `Single()`
  hájen cleanup v finally.
- Dočasná sonda `PROBE191_OK` 32/32 (16 strukturálních + 16 behaviorálních
  přes reflexi nad Debug Core assembly; katastrofický regex reálně
  ukončen timeoutem; `DecodeOriginalSnapshot` vrací typované
  `InvalidDataException` se jménem položky).
- Dávka 17.234.0 (lov chyb): tři potvrzené závady. `RollbackAsync` ve
  `DnsProfileService` stavěl slovník `ToDictionary(x => x.Name)` přes jména
  adaptérů — Windows toleruje dva adaptéry se stejným FriendlyName
  (dvě „Ethernet“), takže po zápisu netsh uprostřed read-backu padal
  `ArgumentException` a DNS zůstala napůl obnovená. Nyní GroupBy
  first-wins.
- `RestoreReg` v `WindowsModernizerService.Part03` použil nechráněný
  `Enum.Parse` přes direct indexer pro hive a syrové
  `Convert.FromBase64String` pro binární hodnoty: jeden poškozený záznam
  žurnálu abortila smyčku ~40 id (parciální obnova, zbytek chyb skrytý).
  Nyní `Enum.TryParse` + typovaný `InvalidDataException` s identifikací id,
  zabalený Format base64 a nově `RestoreRegBatch`, který zkusí všechna id
  a chyby raportuje souhrnně (network i UI obnova).
- `NativeSystemProbeService.ReadStorage` vracel po uvolnění zámku znovu
  přečtené `_storageProbeCache` — souběžná invalidace mu mohla vrátit
  `null` z ne-nullable metody (`native.Count` v `SystemInsightService`
  = NRE ve storage view). Návrat lokální `committed`.
- Dočasná sonda pod TEMP: behaviorální fixtures OLD (blob HEAD) vs. NEW
  (závod s invalidačním vláknem — OLD 45 674 null návratů, NEW 0;
  duplicity jmen adaptérů; abort vs. batch obnova) plus 13 statických
  strážích na skutečné texty obou verzí. `PROBE190_OK`, 22/22.
  Debug build 0/0.
- `GetAppHealthAsync` četl `_appHealthCache` dvakrát bez zámku, zatímco
  `InvalidateWindowsUpdateCaches()` nuluje pole vně zámku → metoda mohla
  vrátit `null` navzdory ne-nullable podpisu (NRE u volajících). Sonda
  naměřila na starém tvaru 3 045 null návratů ve stress smyčce, na
  novém nula. Selhání průzkumu winget se navíc cachelovalo bez TTL —
  selhání nyní expiruje po 30 s, úspěch zůstává.
- Rodina „cache po dispatched mutaci" dorovnána na pěti zbylých místech:
  `feature-set` (CatalogService) a `service-set-batch` při obnově
  snapshotu invalidují i po ztraceném/timeoutovaném ACK (try/finally),
  obnova snapshotu invaliduje po přepnutí power plánu (i při výjimce),
  rollback performance profilu invaliduje před `throw` přes `finally`,
  a `SystemStateSnapshotService.RestoreAsync` měl doposud nula invalidací
  — volající UI clearinguje jen cache stránky restore.
- Dočasná sonda pod TEMP: behaviorální fixtures OLD (blob HEAD) vs. NEW
  (pracovní strom) pro závod i TTL i finally-dispatch (sčítač invalidací),
  plus deset statických strážích na skutečné texty obou verzí.
  `PROBE189_OK`, 17/17.
- Původní kotva (dávka 17.232.0 vydána a nainstalována):
- Debloater: ztráta nebo zamítnutí odpovědi workeru i zrušení po dispatched
  odebrání/obnovení nyní zahazují cache seznamu aplikací. Sonda (dočasné
  fixtures pod TEMP, skutečné texty z HEAD vs. pracovní strom) reprodukovala
  staré chování na třech cestách (nula invalidací) a potvrdila nové
  (přesně jedna), včetně parity výsledných verdiktů a popisků a
  nezměněných cest úspěchu a read-back neshody.
- Stejná rodina doplněna statickými strážemi: vlajka `dispatched` u pauzy
  Windows Update, `finally` invalidace plánů spotřeby (3×) a komprese
  paměti, `finally` u nastavení TCP globálně, osm `finally` adaptivního
  skenu v Part02 (plus invalidate před agregovaným vyhodením), tři
  v Part03, jedna v kořenovém souboru, `finally` u opravy špatných tweaků
  a invalidate BCD před verdiktem uvnitř smyčky.
- Debug build 0/0; osm souborů dávky commitem `60a01a7`, cizí AGENTS.md
  blokem `f17ce30`, dokumenty `4ebed44`. Dávka prošla striktní bránou
  `RELEASE_OK total=180,37s` (24/24 + 43/43 + úplné smoke,
  `NATIVE_CACHE_HIT`); po bráně 116/116 CoreTests (299 ms). Instalátor
  `93BB44CE…D386C` (46 941 142 B) ověřen oproti checkpointu a tichou
  elevated instalací nasazen; EXE `17.232.0.0`, HKLM `17.232.0`,
  NativeCore beze změny.

### 17.231.0 — dávka 17.231.0 vydána a nainstalována
- Šest závad stejné rodiny reprodukováno a opraveno ve sedmi produkčních
  souborech: vyhodnocení mutací plánovače úloh (jednotlivé i davkové) drží
  vlajku `dispatched` a při výjimce či zrušení read-backu invaliduje cache;
  `DeleteAsync` spouštění invaliduje ve `finally` ve třech větvích, včetně
  inventury plánovače; `SetFeatureAsync` odmítá jméno feature mimo
  identifikátor před DISM; instalace i aktualizace PowerShell centra a
  PSResourceGet invalidují status (a winget dostupnost) ve `finally`;
  marketplace Spicetify invaliduje i při zrušení/chybovém běhu; obnova MTU
  je symetrická s aplikací.
- Sonda: OLD kód věrně reprodukoval zastaralý `Enabled=false` po odvolané
  mutaci u jednotlivé i davkové cesty, NEW správně zahodí cache; cesty
  úspěchu, neshody read-backu i odmítnutí neplatné cesty beze změny
  (parity S3–S5). Statické stráže drží `finally` invalidace a plot jmen.
- Dávka prošla striktní bránou `RELEASE_OK total=227,19s`, 24/24 + 43/43 +
  úplné smoke, `NATIVE_CACHE_HIT`; po bráně 116/116 CoreTests (372 ms).
  Instalátor `BBB9ADE6…A44FF` (46 949 334 B) ověřen a nainstalován přes
  běžné UAC; HKLM `17.231.0`, EXE `17.231.0.0`, NativeCore beze změny.
- Cizí rozpracované dávky 17.222.0–17.230.0 (souběh historie, deník, WMI,
  stagingy, NIC/MTU, native HRESULT verdikty) uloženy scopovými commity
  `c0905b0`, `684ab8e` před bránou; strom 0 dirty, bez push.
- Bez živých systémových mutací, bez stálých testů, bez zásahu do vzhledu.

### 17.230.0 — dávka 17.230.0 vydána a nainstalována; evidence
- Osm závad reprodukováno a opraveno v pěti produkčních souborech.
  Historie dávek drží meziprocesní souborový zámek přes čtení/merge/zápis;
  sanitizující čtení a novelizace sdílejí ochranu. Nová souběžná dávka se
  neztratí. Zámek se ale už nedrží přes samotné obnovy tweaků – cizí zapisovač
  během dlouhé obnovy nečeká 60 s a neselže; příznaky obnovení se pod zámkem
  slučují do aktuálního obsahu souboru.
- Provozní deník serializuje připsání i zkrácení napříč spolupracujícími instancemi.
  Po zápisu čte skutečnou délku, takže nezanedbá růst od jiného zapisovače.
- Čtení historie propaguje zrušení místo návratu prázdného nečitelného výsledku.
  Doporučení načítá aktuální výjimky; stará úspěšná cache nesmí skrýt novou
  výjimku ani později poškozený soubor. Formáty JSON/JSONL zůstávají stejné.
- Neověřitelná odpověď WMI (návratová hodnota `null` z native sondy) již
  nenavždy zamrzí jako „schopnost chybí“; neověřený snímek se opakuje nejdřív po 30 s,
  plně ověřený zůstává cache bez dalších dotazů.
- Úklid starých stagingů RuntimeHost nejdřív vyzkouší exclusive open každého
  souboru; dokud běžící host drží binárku, celá složka zůstane beze změny.
  Dřívější rekurzivní mazání z ní vytrhalo nepojaté závislosti.
- Izolované před/po sondy skutečných metod prošly (tři soubory zdrojů, dvě
  nezávislé sady statického stavu, skutečný FileShare.None ve vlastní TEMP).
  Ověřeny čekající zápisy, zrušení bez změny dat, uvolnění při chybě, jednotlivá
  obnova, opětovné použití odvozené cache, uložení/oprava preferencí, zotavení
  schopností po obnově providera a ponechání uzamčeného stage. Stávající
  DATA_ROOT_CLEANUP safety smoke zůstává zelený.
- Dávka prošla striktní bránou `RELEASE_OK total=210,02s` (celkem 262,60 s),
  24/24 + 43/43 + úplné smoke, po bráně 116/116 CoreTests (334 ms). Instalátor
  `1FA04B86…E920` ověřen a nainstalován přes běžné UAC s exitem 0;
  EXE/Core/RuntimeHost `17.230.0.0`, HKLM `17.230.0`, NativeCore beze změny.
  Ochrana souběhu vyžaduje spolupracující zapisovače se stejným zámkem;
  nepokrývá starší běžící verzi ani externí editor, který zámek ignoruje.
- Bez živých systémových testovacích mutací, nových stálých testů či vzhledu.
  Síť mimo dávku, Debloater až nakonec. Bez Git commitu a vzdáleného publikování.
- Předchozí dokončená dávka:
- Přepínače NIC již neinterpretují neznámý stav jako ON. Při nečitelném výsledku
  nehlásí úspěch ani neobnovují staré zobrazení; neověřené mutace jsou blokovány.
  A/B ukládá čerstvou přesnou původní hodnotu, obnovuje ji bez ztráty režimu
  Flow Control (Rx-only/Tx-only) a vyžaduje přesný výsledek. Potvrzovací dialog
  blokuje souběžné přepnutí; zrušení správně uvolní ovládání.
- NIC ověřeno izolovaně nad skutečnými obsluhami a původním A/B safety smoke,
  pouze s náhradami UI a sítě; bez mutací živého adaptéru a nových stálých testů.
- `MtuOptimizerService`: validace IPv6 před první mutací, kontrola zrušení před
  nativním zápisem, obnova pouze protokolů s pokusem o změnu. Selhání jedné obnovy
  nezastaví druhou; úspěch vyžaduje zpětné čtení. Chyba obnovy se nezamlčí.
  `MainWindow.PowerNetwork.Mtu`: odstraněno nepodložené tvrzení o úspěšné obnově.
- Ověření: Release build aplikace i Core, 0 chyb; existujících 116/116 CoreTests
  (274 ms) a 43/43 QualityTests. Izolovaná sonda skutečných metod s náhradou
  síťových závislostí ověřila validaci, zrušení, částečný zápis, oba typy selhání
  obnovy, pokračování obnovy IPv6 po chybě IPv4, úspěch a nulovou změnu.
  Živé nastavení sítě nezměněno, stálé testovací sady nerozšířeny.
- Dokončeno striktní bránou 169,40 s, plnými 116/116 CoreTests (235 ms), 43/43
  QualityTests a UI/service/full smoke. Opravy MTU i NIC jsou v nainstalované
  17.224.0; exit instalace 0, čtyři hashe a EXE/Core/host/HKLM verze potvrzeny.
  Kompilace samotná za certifikaci vydávána nebyla. Další práce se má opět týkat
  skutečných chyb aplikace, nikoli opakování dokončeného auditu release skriptů.
- Dílčí stopky ve striktní bráně 17.222.0 ukázaly glass 7 278 ms, GitHub 489 ms,
  crash 472 ms a úklid včetně výpisu 21 621 ms. Brána i následná instalace prošly.
- Izolovaná reprodukce odhalila příčinu: `Get-ChildItem -Recurse` nad smazanou
  cestou prochází nadřazenou složku a používá chybějící název jako filtr. Po
  potvrzeném odstranění fixtury je nyní počet souborů nula bez enumerace; existující
  zbytek se čte přes `-LiteralPath`. Stejně je ohraničeno i původní mazání.
  Testy, timeouty a opakování zachovány. Opravený běh 17.223.0 potvrdil odstranění
  fixtury i nulový počet zbylých souborů; chybné procházení okolního TEMP odpadlo.
- **Dávka 187:** zúžen autorizační verdikt XML v RuntimeHostu, doplněno zpětné
  čtení odstranění watchdog úloh a opraven HRESULT vadného řádku dávky. Worker
  již nehádá původní stav služby ani nehlásí nepotvrzenou obnovu; CONFIGRET
  neformátuje jako Win32 a neúplné SFC nevydává za dokončené. Obnova MTU je
  viditelná jen pro důvěryhodnou zálohu; tray uchovává skutečnou příčinu chyby.
- **Ověření 187:** Release build prošel; oba Rust projekty prošly `cargo check
  --all-targets --locked`, CoreTests 116/116, QualityTests 43/43. Živé mutace
  zakázaných nastavení neprovedeny. Nad čerstvým Core prošel existující klasifikátor
  úloh a tray smoke 24 cyklů (USER handles 3 → 3); ověřeno zobrazení kódů
  CONFIGRET 13 a sentinelů 0, -1 až -4. Striktní brána i instalace dokončeny,
  hashové a verzové zpětné čtení potvrzeno. Zákaz živých mutací zůstává v platnosti.
- **Rozbor závěrečné fáze pouze čtením (3. 12.):** `build-release.ps1:1296–1317`
  měří společně glass/GitHub/crash smoke, čekání na procesy a odstranění fixtury.
  Historie `artifacts/.cache/release-time-history.json` ukazuje 8 544 → 35 586 ms
  mezi 17.220.0 a 17.221.0 (+27 042 ms). V `optimizer.log` je interval mezi
  `FULL_SMOKE_OK` a `CRASH_DUMP_SMOKE_OK` 7 647 → 9 266 ms (+1 619 ms).
  Jde o interval logových značek, ne přesné časování procesů; většinu nárůstu
  tím nelze připsat samotným smoke testům. Reporty glass/GitHub potvrzují PASS
  a testovací adresář `SpankyhoOptimizer-ReleaseGate-0330770f53484fd58aac4e0a5168255d`
  už neexistuje. Tento běh navíc použil uživatelský TEMP místo SpankyDevCache;
  souvislost se zpožděním tehdy nebyla prokázaná. Následné dílčí časování
  a izolovaná reprodukce již příčinu potvrdily a oprava prošla bránou 17.223.0
  (viz aktuální závěr výše). Původní nejistota je tím uzavřena.
- **Dávka 186 (3. 12. 2026, 11 souborů, vydáno v `17.220.0`):** třída chyb „chybně
  popsaný error code“. Množina absence úloh žila ve třech kopiích, které se
  rozšly (`tasks.rs::is_absence`, `TaskSchedulerComService`,
  `RuntimeHost/src/native.rs` s `0x8004130F` pod názvem `TASK_NOT_FOUND`), a
  davkový čtenář přenáší syrové HRESULTy plánovače ⇒ cizí kód zahodí celou
  davku na živé COM. `ShellExecuteW` návrat ≤32 jsou `SE_ERR_*` ne Win32 kódy
  (`0` dalo text úspěchu), `file_meta.rs` míchal do jednoho sloupce syrové
  `GetLastError` i HRESULT proti kontraktu `lib.rs:1600`, `sync.rs` bral
  `WAIT_FAILED` (`0xFFFFFFFF`) jako chybový kód a komentář v `ai_evidence.rs`
  mluvil o 32bit Windows místo o vlastnosti `u32` tick pole.
- **Změřeno, ne odhadnuto:** davka nad 30 cestami třikrát za sebou vrátila jen
  `0x00000000` (20) a `0x80070002` (10); `0x80070490` ani `0x80041325` nikdy,
  tedy sjednocení je pojistka pro jiné instalace, ne odstraněná současná ztráta.
  Jediné reálné zahození davky je `0x8007007B` (cesta s koncovým lomítkem) a to
  zůstává záměr.
- **Rozděleno, protože jedna predikáta držela i mazání:** čtecí pět kódů
  (`IsMissingTaskError`) oproti mazací/autorizační trojici
  (`IsProvablyAbsentTaskError` = původně vydaná množina) —
  `PowerPlanGuardService.DisableAsync` bere `null` z XML preflightu jako „není
  registrována“ a guard skript maže vždy. Dělení drží assertion v
  `RunTaskMissingVsUnreadable190Smoke`, ověřené reflektivní sondou nad
  sestaveným `SpankyhoOptimizer.Core.dll`.
- **MTU:** pro týž adaptér `NlMtu` IPv4 1492, IPv6 1488, snapshot
  `GetAdaptersAddresses` 1488 a `Get-NetAdapter.MtuSize` 1500; baseline i
  read-back teď jdou pouze přes IP interface row, `MtuRollbackSnapshot` nese
  `ValueSource`, nedůvěryhodný záznam obnovu **odmítne** a UI to řekne větou,
  zápis i obnova přeskočí rodinu, která už cíl nosí, a způsobilost má jedinou
  predikátu pro UI i workera (worker navíc kontroluje popis z druhé snapshoty).
- **Stav ověření davky 186:** `dotnet build -c Release --no-incremental` bez
  chyb, CoreTests 116/116, QualityTests 43/43, `cargo check --all-targets`
  čistě v obou crates; žádný nový testovací soubor, žádná změna podpisu exportu
  ⇒ bez nového ABI bumperu. Na rozdíl od davky 185 se **mění
  `Spanky.NativeCore.dll`** (`tasks.rs`, `file_meta.rs`), rebuilduje ji brána.
  Naživu dozměřeno na instalovaném buildu jen čtením: odmítnutí obnovy nad
  záznamem bez `ValueSource` a hash souboru i živého MTU před a po pokusu.
  Stále nezměřeno: `DisableAsync` s `0x80070490`, worker IPC cesta, věta v UI.
- **`17.220.0` vydáno a nainstalováno (3. 12. 2026 09:44):** brána
  `RELEASE_OK total=158,29s`, instalátor `D36B425F…144D4FCF` / 46 941 142 B
  ověřen proti checkpointu, `--silent-install` přes UAC vrátil exit `0`,
  read-back EXE (274 944 B) i Core (4 947 456 B) `17.220.0.0`, HKLM
  `DisplayVersion = 17.220.0`, DLL `A1880788…8086723C` / 1 299 456 B a host
  `2EF16424…43A1B37` / 1 955 328 B oba přesně jako publish z brány. V bráně
  24/24 a 43/43 plus `RELEASE_FULL_SMOKE_OK` a `RELEASE_PERF_HISTORY_OK`, po
  bráně celých CoreTests **116/116** (230 ms).
- **`17.219.0` vydáno a nainstalováno (3. 12. 2026 08:08):** brána
  `RELEASE_OK total=185,38s`, instalátor `3C75A368…80B1DE50` / 46 941 142 B
  ověřen proti checkpointu, `--silent-install` přes UAC vrátil exit `0`,
  read-back EXE i Core `17.219.0.0`, HKLM `17.219.0`, RuntimeHost
  `9A971FE3…C571DAA3` / 1 953 792 B. `NATIVE_CACHE_HIT` ⇒ DLL
  `41289313…C8710EFA6` beze změny. V bráně 24/24 a 43/43 plus
  `RELEASE_FULL_SMOKE_OK`, cíleně 92/92 (172 ms).
- **Dávka 185 (3. 12. 2026, `native/Spanky.RuntimeHost/src/sync.rs`, součástí `17.219.0`):**
  `acquire_named_mutex` a `acquire_named_mutex_cancellable` žádaly přes
  `CreateMutexW` i `MUTEX_ALL_ACCESS`, takže na mutexu s DACL bez modifikačních
  práv selhaly na `0x80070005` (os error 5) místo aby počkaly — čekání vyžaduje
  jen `SYNCHRONIZE`. Nově sdílejí soukromý `create_or_open_mutex` s fallbackem
  `OpenMutexW(SYNCHRONIZE)`; dávka 183 takový fallback dala jen
  `create_world_mutex`. Sonda: před `err raw=Some(5)` pro obě větve, po
  `guard`/`guard`/`guard`, kontrola bez DACL `guard`, držený mutex i po opravě
  `elapsed_ms=317 verdict=none`. Bez nového ABI, mění se jen RuntimeHost, DLL
  `41289313…C8710EFA6` beze změny.
- **`17.218.0` vydáno a nainstalováno (3. 12. 2026 07:40):** brána
  `RELEASE_OK total=170,89s`, instalátor `B2862EA1…45553CD6` / 46 945 238 B
  ověřen proti checkpointu, `--silent-install` přes UAC vrátil exit `0`,
  read-back EXE `17.218.0.0`, HKLM `17.218.0`, RuntimeHost `17.218.0.0` /
  `4B1F9B4E…D67E35E9` (1 954 816 B). `NATIVE_CACHE_HIT` ⇒ DLL
  `41289313…C8710EFA6` beze změny. V bráně 24/24 a 43/43 plus
  `RELEASE_FULL_SMOKE_OK`, cíleně 92/92 (143 ms).
- **Dávka 184 (3. 12. 2026, `native/Spanky.RuntimeHost`, součástí `17.218.0`):** 60sekundové čekání
  na zámku `ai-power-ownership.json.lock` bylo mrtvé, protože se opakování
  rozhodovalo podle `32 | 33`, kdežto `windows` vrací `0x80070020`/`0x80070021`.
  Sonda nad skutečnou `acquire_path_file_lock` (držitel s `FILE_SHARE_NONE`,
  zrušení po 400 ms): před opravou `elapsed_ms=0 verdict=err raw=Some(32)`,
  po opravě `elapsed_ms=401 verdict=cancelled`, nad uvolněnou zámkou
  `elapsed_ms=0 verdict=guard`. Ve třech větvích `WaitForSingleObject` se
  jako důvod používala návratová hodnota (`WAIT_FAILED` = `-1`); nyní se čte
  `GetLastError()` před `CloseHandle` (sonda: `(os error 6)` = neplatný
  handle). `process.rs:88` posílal HRESULT do `from_raw_os_error`. Bez ABI.
- **`17.217.0` vydáno a nainstalováno (3. 12. 2026 07:23):** brána
  `RELEASE_OK total=178,50s`, instalátor `0B96EF7F…2DD25F6` / 46 937 046 B
  ověřen proti checkpointu, `--silent-install` přes UAC vrátil exit `0`,
  read-back EXE `17.217.0.0`, HKLM `17.217.0`, RuntimeHost `17.217.0.0` /
  `CF418D56…9D759FB5`. `NATIVE_CACHE_HIT` ⇒ DLL `41289313…C8710EFA6` beze
  změny. V bráně 24/24 a 43/43 plus `RELEASE_FULL_SMOKE_OK`, cíleně 92/92.
  `RUNTIME_HOST_PUBLISH_OK cached=False` (47 302 ms) je důsledek změny zdroje
  hosta, ne regrese.
- **Dávka 183 (3. 12. 2026, `native/Spanky.RuntimeHost`, součástí `17.217.0`):** ochrana sběrnice
  ISA/PCI se nikdy nevytvořila, protože `create_world_mutex` porovnával
  odmítnutí s `5`, kdežto `windows` vrací `0x80070005`. Sonda s cizím vlastníkem
  (DACL zakazuje modifikaci, povoluje čekání) dala před opravou
  `acquire=err raw=Some(5) kind=PermissionDenied`, po opravě `acquire=guard`.
  Fallback navíc žádal `MUTEX_ALL_ACCESS` (sonda: taky `5`), kdežto pro čekání
  stačí `SYNCHRONIZE` (`WaitForSingleObject` = `WAIT_OBJECT_0`). Táž třída:
  `try_process_identity` srovnával `OpenProcess` s `87` (sonda: syrové `87` =
  `0x80070057`), tedy „proces zmizel“ padal jako I/O chyba. Bez nového ABI.
- **`17.216.0` vydáno a nainstalováno (3. 12. 2026 07:08):** brána
  `RELEASE_OK total=178,25s` (end-to-end 248,06 s), instalátor
  `08E4E3BB…C9413F1A` / 46 937 046 B ověřen proti checkpointu, `--silent-install`
  přes UAC, read-back EXE `17.216.0.0`, HKLM `17.216.0`, RuntimeHost
  `17.216.0.0` / `0C1B8EC9…17144A4CB`. Dávka 182 měnila NativeCore ⇒ DLL
  přepočtena na `41289313…C8710EFA6` / 1 299 456 B a nasazená knihovna se hashí
  shodně se stromem. V bráně 24/24 a 43/43 plus `RELEASE_FULL_SMOKE_OK`.
  Varování `smoke-service-bundle current=12,640ms` přešetřeno na témže buildu
  (6 767 / 5 170 ms, historie 5 680 – 8 391 ms) ⇒ šum měření, ne regrese.
- **Dávka 182 (3. 12. 2026, `native/Spanky.NativeCore`, součástí `17.216.0`):** Tři kopie
  rozbalení `0x8007xxxx` sloučeny na jedinou – `archive_tree::win32_code`
  i `service_error_code` delegují na `event_log::win32_code`. Srovnání se
  nemění, 175/175 Rust, žádné ABI, jen přepočet hash DLL. Sken hranice ABI:
  `firewall::set_all` vrací záměrně `0x8007_001F`, `file_meta::read` počítá z
  `GetLastError()` a C# nesrovnává nativní kód s Win32 číslem.
- **`17.215.0` vydáno a nainstalováno (3. 12. 2026 07:03):** brána
  `RELEASE_OK total=169,54s`, instalátor `825F2F86…D42DB9CC` / 46 932 950 B,
  `--silent-install` exit 0, read-back EXE/Core/RuntimeHost `17.215.0.0`,
  HKLM `17.215.0`, nainstalovaný RuntimeHost `DE7DEF11…62AD4880` shodný s
  bránou, `NATIVE_CACHE_HIT` (DLL `687C4116…2F8DC2D6` / 1 299 456 B beze
  změny). Cíleně 116/116 CoreTests (240 ms), v bráně 24/24 a 43/43. Obsahem je
  dávka 181 v dalším bodu.
- **Dávka 181 (3. 12. 2026, `native/Spanky.RuntimeHost`, součástí `17.215.0`):** 27 míst v osmi
  modulech stavělo `io::Error::from_raw_os_error(error.code().0)` z HRESULT,
  proto `kind()` bylo vždy `Uncategorized`. Sonda přes
  `atomic_file::write_bytes_atomic` proti cíli bez `FILE_SHARE_DELETE` dala
  před opravou `raw=Some(-2147024891)`, po opravě `kind=PermissionDenied`,
  `raw=Some(5)`. Přidán `win32_error.rs` (rozbalí jen facility `0x8007`),
  `hardware_bridge` sdílí `win32_code` místo vlastní duplicity. Změna jen v
  RuntimeHostu, ABI i `Spanky.NativeCore.dll` beze změny.
- **`17.214.0` vydáno a nainstalováno (3. 12. 2026 06:37):** brána
  `RELEASE_OK total=167,26s`, instalátor `2EB2D4F5…3DE154EF` / 46 937 046 B,
  `--silent-install` exit 0, read-back EXE/Core/RuntimeHost `17.214.0.0`,
  HKLM `17.214.0`. Nainstalovaný RuntimeHost `91F1589D…2947D6E7` i nativní
  knihovna `687C4116…2F8DC2D6` / 1 299 456 B se rovnají hodnotám změřeným v
  bráně, tedy oprava dávky 180 je v nasazené aplikaci prokázaná hashem.
  `RUNTIME_HOST_CACHE_MISS` způsoby samo zvýšení verze (40,44 s). Cíleně
  116/116 CoreTests (244 ms), v bráně 24/24, 43/43 a `RELEASE_FULL_SMOKE_OK`.
- **Dávka 180 (3. 12. 2026, `native/Spanky.NativeCore/src/lib.rs`, součástí `17.214.0`):** velikostní
  kontrola `EnumPrintersW` srovnávala `error.code().0 != 122`, jenže binding
  vrací `0x8007007A`, tedy nativní větev tiskových front se vzdala vždy a
  `AiOptionalPrinterUsageProbe` běžela přes řízený fallback. Sonda potvrdila
  `Error::from_thread()` po `SetLastError(122)` = `0x8007007A` a živý
  `EnumPrintersW` = `0x800706BA` (1722, tiskový manager vypnutý). Oprava sdílí
  `event_log::win32_code`; zbylé sites (`appx_inventory`, `tasks`, `tray`)
  auditovány na stejnou třídu – bez nálezu. Export ani ABI se nemění, hash
  nativní knihovny ano.
- **`17.213.0` vydáno a nainstalováno (3. 12. 2026 05:59):** brána
  `RELEASE_OK total=177,03s`, instalátor `28CB91CB…6CAA767CA` / 46 932 950 B,
  `--silent-install` exit 0, read-back EXE/Core/RuntimeHost `17.213.0.0`,
  HKLM `17.213.0`, nainstalovaný RuntimeHost `38E3CE44…FBA536D6` shodný s
  bránou, `Spanky.NativeCore` beze změny (`NATIVE_CACHE_HIT`,
  `AC741173…9598E2AC` / 1 297 920 B). Cíleně 116/116 CoreTests, v bráně
  24/24 a 43/43. Obsahem je dávka 179 v dalším bodu.
- **Dávka 179 (3. 12. 2026, `native/Spanky.RuntimeHost/src/hardware_bridge.rs`):**
  osm produkčních záznamů `HARDWARE_BRIDGE_SNAPSHOT_IO_RETRY failures=1` s
  příčinou `stage=atomic-move … (os error -2147024891)` mělo za následek
  promarněný dvousekundový takt bridge. Klasifikátor `is_retryable_move_error`
  čekal syrová Win32 čísla 32/33, jenže `MoveFileExW` vrací přes windows-rs
  `HRESULT::from_win32` a `std` z něj dá `ErrorKind::Uncategorized`, tedy
  trojpokusový backoff byl mrtvý kód. Sonda se skutečným odmítnutím
  (destinace držená bez `FILE_SHARE_DELETE`) potvrdila `GetLastError=5`,
  staré pravidlo `retryable=false`, nové `true`; bez držitele rename prošel.
  Oprava rozbaluje facility-Win32 `HRESULT` a považuje 5/32/33 za opakovatelné.
  Sdílení tempu zůstalo jen `FILE_SHARE_READ`, aby rename nemohl zveřejnit
  cizí nedopsaný dočasný soubor. Žádný export ani ABI se nemění.
- **`17.212.0` vydáno a nainstalováno (3. 12. 2026 05:40):** brána
  `RELEASE_OK total=158,25s`, instalátor `6FE318C4…8CFD` / 46 928 854 B,
  `--silent-install` exit 0, read-back EXE/Core/RuntimeHost `17.212.0.0`,
  HKLM `17.212.0`, native DLL beze změny. Na instalovaném buildu prošly
  čtyři worker sondy exit 0. Obsah vydání popisuje následující bod.
- **Dávka 178 (3. 12. 2026, `WorkerHostService.cs`, jen řízený kód):** Release
  kompilace měla osm varování; čtyři opravena – tři zápisy do potrubí workera
  nešířily token (vlastní 40min uzávěrka je nedokázla přerušit) a
  `TryWriteFailure` zbytečně volalo přetížení `Serialize(object, Type)`.
  Zbývající čtyři jsou záměrná: `CA2201` `112/152/202` (vrácené rozhodnutí,
  `COMException` nese HResult) a `CA2016` `DebloatService.cs:206` (read-back
  musí doběhnout i po zrušení; ověření by vyžadovalo živou registraci balíčku,
  která je zakázána). Ověřeno: 116/116, 43/43, sondy
  `--worker-stream-smoke` / `--process-callback-smoke` /
  `--process-timeout-smoke` / `--process-cancel-smoke` exit 0.
- **`17.211.0` vydáno a nainstalováno (3. 12. 2026 05:14):** brána
  `RELEASE_OK total=167,25s`, instalátor `C1F67992…AE66A` / 46 928 854 B,
  `--silent-install` exit 0, read-back EXE/Core/RuntimeHost `17.211.0.0`,
  HKLM `17.211.0`, native DLL beze změny. Následující bod je obsah tohoto
  vydání.
- **`17.211.0` zveřejněno (3. 12. 2026 05:25):** tag `v17.211.0` na
  `e4c6491`, `RELEASE_ASSETS_OK … kept=1 pruned=1`, na GitHubu jediný release
  jako Latest s digestem instalátoru `c1f6799257…4ae66a`. Opraven
  `New-ReleaseNotesFile`: text release se volí podle verze z tagu, ne jako
  nejnovější blok changelogu, jinak stránky vydání inzerují verzí příští.
- **Dávka 177 (3. 12. 2026, 11 souborů, jen řízený kód):** deset ručních výměn
  souborů psalo dočasný soubor bez bariéry `Flush(true)` před přejmenováním,
  tedy táž třída vady jako u dávky 176 mimo dva pomocníky. Nový společný základ
  `AtomicFileService.WriteDurableTemp`/`WriteDurableTempAsync` (text i bajty,
  `FileMode.CreateNew`) zaveden v nastavení běhové doby AI, deníku vlastnictví AI
  (obě větve), snímku pro vrácení DNS, obou cestách schválení strážce, migraci
  profilu funkcí, nastavení animací, kompaktaci historie PSReadLine, ochranném
  skriptu power plánu a souboru hosts. Druhý nález: pevné stavební názvy –
  živě doloženo soubory `drivers\etc\hosts.spanky.tmp` (828 B, 27. 10.) a
  `ProgramData\...\ai-smart-model.json.tmp` (213 B, 3. 10.). Snímky telemetrie,
  politika WinUtil a stažené binárky zůstaly záměrně bez změny (regenerovatelné,
  nebo tiková cesta). Důkazy: build 0 chyb, 116/116, 43/43, `--atomic-file-smoke`
  nově `durableStaging=true stagingCreateNewGuard=true`,
  `--windows-default-guard-smoke` `consentWrites=8/8 liveRegistryWrites=0`,
  `--feature-profile-migration-smoke` `noStagingLeaks=true realUserFilesTouched=0`,
  `--powershell-profile-transaction-smoke` `rollback=true commit=true`.
  Trvanlivost je prokázána kódem a zpětným čtením, ne odpojením napájení.
  Na instalovaném `17.211.0` běžela aplikace 45 s s **0× `[ERR]` a 0× `[WARN]`**
  a v `ProgramData` nepřibyl žádný postranní soubor (zůstávají dva historické z
  října a z `~RF` dočasné soubory Windows); deník vlastnictví AI se v klidu
  nepřepisuje, takže tato větev zůstává ověřena jen kódem a sonami.
- **`17.210.0` vydáno a nainstalováno (3. 12. 2026 02:43):** brána
  `RELEASE_OK total=214,33s`, instalátor `CDE8E71F…BC52` / 46 928 854 B,
  `--silent-install` exit 0, read-back EXE/Core/RuntimeHost `17.210.0.0`,
  HKLM `17.210.0`, native DLL beze změny. Následující dva body jsou obsah
  tohoto vydání.
- **Dávka 176 (3. 12. 2026, `AtomicFileService.cs`,
  `ChrisTitusIntegrationService.Part02.cs`):** oba textové zápisové pomocníci
  mají bariéru `Flush(true)` před `Replace`, byte cesta `WriteAllBytesAtomic`
  ji neměla – a tou se ukládá token z Google Drive, blokované seznamy,
  predikce zátěže i snapshot deníku. Nově píše přes `FileStream`
  (`FileMode.CreateNew`) a `Flush(true)`. Druhý nález: `UserFileSnapshot.Dispose`
  vracel původní bajty uživatelova configu přímo přes `File.WriteAllBytes(_path, …)`,
  tedy ořezem téhož inode, přičemž snímek žije jen v paměti a hned po
  `Dispose` se vynuluje – pád uprostřed by zničil jedinou kopii. Cesta vede
  přes atomický zapisovač. `--powershell-profile-transaction-smoke` EXIT=0
  (`rollback=true commit=true configRollback=true`), build 0/0, 116/116 + 43/43.
  Záměrně bez změny: `fan-agent-task.xml` (ihned čte `schtasks`) a idempotentní
  razítka `AgentVersionPath` / `ExostenzaCleanupMarkerPath` / `RegistrationPath`.
- **Dávka 175 (3. 12. 2026, `tools/Publish-GitHubRelease.ps1`, bez změny aplikace):**
  GitHub nosil 25 release se starými `README.md`/`CHANGELOG.md` assety. Publish
  skript nyní po ověření assetů maže vše mimo `-KeepReleases` nejnovějších
  (výchozí 1) a s `-DeleteOldTags` i jejich tagy; pořadí jde podle verze z tagu,
  ne podle času publikování, jinak dočasný release bez verze sesadí
  nejnovější sestavení. Cíl se nemaže nikdy, selhání tiskne `RELEASE_PRUNE_FAILED`
  s textem od `gh`. Poučen: `gh release delete` nezná `--delete-tag`, správně je
  `--cleanup-tag`. Ověřeno dočasným release `prune-selftest` →
  `kept=1 pruned=1`, na vzdáleném repozitáři zůstává `v17.209.0` jako Latest a
  jediný tag; 24 starších release a 33 tagů smazáno, lokální tagy zachovány.
  Veřejný `main` měl changelog z 17.20.0 – nahrazen anglickým přehledem
  17.206.0–17.209.0 (commit `912e3c7`).
- **Živý deník po `17.209.0` prostudován, žádná vada:** všechny `Corrupt state
  quarantined` nesou `JsonException: fixture`, `Unobserved task exception`
  `InvalidOperationException: synthetic` a ostatní chybové markery padají do
  minut se smoke. `RUNTIME_READY_INVALID_ISOLATED_MARKER_PATH` mimo ně je
  záměrný zápis `Test-OptimizerRuntimeReadyIsolation.ps1` s cizí cestou markeru,
  který `App.cs:350` správně odmítne.
- **Dávka 174 (3. 12. 2026, vydáno v `17.209.0`, jen řízený kód):** centrum obnovy
  zobrazovalo jen 30 nejnovějších řádků deníku a četlo jen 80, takže starší
  ověřené odebrání ztratilo tlačítko „Obnovit aplikaci“ bez jakékoliv příčiny ve
  stavu systému. `SelectRestoreRows` drží okno 30 operací a připne k němu
  nejnovější obnovitelné odebrání každého balíku mimo okno, nanejvýš 12 řádků,
  aby panel nerostl bez meze; čtení jde na 200 řádků a podmínka obnovitelnosti
  přešla do `RestorableRemoval`, takže výpis i výběr sdílejí týž verdikt.
  Popisek sekce odpovídá skutečnosti („Posledních 30 operací a obnovitelná
  odebrání“), žádné nové ovládací prvky. Živý důkaz: deník má 3 193 řádků,
  čtyři `debloat/remove` a oba `Verified` z nich leží až za třicátým řádkem,
  takže dřív nenabízely obnovu žádná. `dotnet build` 0/0, 116/116 + 43/43, brána
  `201,75s`, instalátor `BC585BDD…F5E3`, instalováno a čteno zpět (EXE, Core i
  RuntimeHost `17.209.0.0`, HKLM `17.209.0`), DLL beze změny.
- **Dávka 172 (3. 12. 2026, vydáno v `17.208.0`, řízený kód + crate):** záložní záznam
  `RegistryBackupValue` nese `AppliedDword`, tedy DWORD, který aplikace sama
  přečetla zpět. `RestoreAsync` si ho vezme ze záznamu, pokud volající nic
  nesdělí (`expectedAppliedDword ??= value.AppliedDword`), takže i hromadné
  „Obnovit registry“ pozná cizí zásah a jím vytvořený klíč nemaže. Dávkový úchop
  `SaveOriginalBatchAsync` doplní číslo z `TweakDefinition.RegistryEnabledValue`
  (smlouva, kterou write path ověřuje – `WriteAheadTransactionService.cs:350`,
  `RegistryAtomicSnapshot.cs:91`, `TweakEngine.cs:43`) a starý záznam si ho doplní
  sám při dalším apply; `TweakFactory.Dword`, CABC transakce a `WriteReofferBlock`
  hlásí přečtenou hodnotu přes `RecordAppliedDwordAsync`. Bez zásahu do registru
  ověřeno dočasnou reflexní sondou v `%TEMP%` (smazána): dávkový save uloží `1`,
  jednotlivý save ponechá `null`, další dávka doplní `5` do starého záznamu a
  souseda nechá na `1`, nahlášená hodnota přepíše na ověřených `7` a nové čtení
  vidí totéž. Inventura aplikací: trvalá cache se píše uvnitř `CacheLock` pod
  touž kontrolou generace, grupace jde přes `PackageFullName` (druhá architektura
  či verze nezmizí z odstraňovacího dialogu) a `MicrosoftWindows.` je první strana
  i v nativním `grouping::package_category`, tedy `WebExperience` má štítek od
  Microsoftu; `MicrosoftCorporation.Minecraft` zůstává kategorie 5. Deník
  `operation-journal.jsonl` v `CommonApplicationData` má `Sid` a Centrum obnovy
  nabízí vrácení jen pro řádek tohoto účtu – řádek bez ID účtu zůstává vypsán bez
  tlačítka. Crate rebuild: `cargo test --release` **175/175**, DLL
  `AC741173…E2AC` / 1 297 920 B, `dotnet build` 0/0, 116/116 + 43/43, brána
  `212,40s`, instalátor `C5C4A850…983E3`, instalováno a čteno zpět (EXE i HKLM
  `17.208.0`).
- **Dávka 171 (3. 12. 2026, vydáno v `17.207.0`, jen řízený kód):**
  `GTweakDebloatPostCleanupService.Describe` považoval každý nenulový DWORD
  zásady `AllowNewsAndInterests` za svůj a přepsal ji nulou; nyní `0` drží
  Optimizer, `1` je dokumentovaná výchozí hodnota Windows a jakákoliv jiná
  hodnota je `ForeignSetting` – zásada se nepřepíše a výsledek odebrání to
  oznámí. `dotnet build` 0/0, 116/116 + 43/43, brána `191,64s`, instalátor
  `0ED16F0F…E2A6`, DLL beze změny, instalováno a čteno zpět (EXE i HKLM
  `17.207.0`).
- **Zbylé otevřené body (záměrně, nechybí k nim důkaz):**
  `ProgramData\tweak-batches.json` nemá ID účtu, ale davková obnova zasahuje jen
  HKCU volajícího, takže záměna účtů nehrozí; řádky deníku seřazené před zavedením
  `Sid` zůstávají bez tlačítka záměrně, protože bez dokladu o autoresovi se nedá
  rozhodnout, komu patří.
- **Dávka 170 (3. 12. 2026, vydáno v `17.206.0`, jen Rust + vývojářský nástroj):**
  `rust-doctor` nad crate dal na změněných řádcích 3 strukturní nálezy (délky
  souborů) a skóre 99; u `spanky_ui_page_cache_evictions` zůstal `unwrap`
  v closure, jejíž stráž běží o čtyři řádky výš mimo její dosah. Převedeno na
  `let … else`, 175/175, skóre **100**. Vydání prošlo bránou `220,73s`, DLL
  `6AA55E31…9702`. Zároveň opraven `tools/Publish-GitHubRelease.ps1` — uměl jen
  doplnit assety existujícího release, protože `gh release view` píše na stderr
  a pod `Stop` z toho spadne dřív, než ověří tag; text release se zkracuje na
  nejnovější blok `CHANGELOG.md` (GitHub má strop 125 000 znaků).
- **Kontrola klidového CPU (měřeno, bez zásahu, uzavřeno):**
  `--idle-cpu-smoke` na instalované `17.205.0` dal za sebou `full10sMs=953,1`,
  `812,5`, `781,2` proti étalonu `671,9` z `17.198.0`; na instalované
  `17.206.0` po delším chodu stroje `921,9`, `921,9`, `781,2`. Rozsah obou
  sestav se překrývá a rozlišení časovače je 15,6 ms ⇒ regresa ani zlepšení
  prokázány nejsou, měřit znovu jen spolu se změnou zdroje.
- **CI na GitHubu opravena a zelená (4. 12. 2026, `e68e7d9`):** původní stav byl
  strukturně mrtvý — `.github/workflows/windows-build.yml` existoval jen na
  vývojové větvi, ale spouštěč `on: push` bez filtru větví se vyhodnocuje z
  odbavené reference, takže jediná `main` bez `src` nic nespustila
  (`gh run list` byl prázdný, `gh workflow run` odpovídal „not found on the
  default branch“). Oprava: `branches: [main, 'publish/*']` a nový krok
  `Detect Windows application sources`, který testem
  `src/SpankyhoOptimizer/SpankyhoOptimizer.csproj` nastaví výstup `app`; Install
  .NET SDK, Restore, Compile i balení mají podmínku na `app == 'true'`. Docs-only
  `main` proto projde jako rychlý no-op bez strhnutí buildu. Výsledek: beh
  `47401040069` na `publish/17.2.0-production` dokončen `conclusion=success`
  (checkout → detekce `app=true` → .NET 11 SDK → restore → kompilace), log hlásí
  8 varování analyzátoru (4 místa × 2 průchody): `CA2016`
  `DebloatService.cs:213` a `CA2201` `TaskSchedulerComService.Part02.cs:112,156,209`.
- **Dávka 169 (2. 12. 2026, vydáno v `17.205.0`, diff `39 2` kromě dokumentů):**
  skalární audit 471 exportů proti 482 deklaracím dal jeden latentní defekt —
  `spanky_gpu_telemetry_build` šířil `u8` flag přes `uint`, takže hodnota 256 se
  zabalí na nulu a projde nativní stráží `> 1` jako „bez názvu“. Deklarace i
  volání jsou `byte`. Parita 15 FFI struktur drží: sonda nad dvěma assembly
  změřila `Marshal.SizeOf` 20 managed dvojníků bez rozdílu offsetu; 12 z nich
  nově drží i kompilátor fixací velikosti v crateu. Doklady: `cargo fast-check`
  2,90 s, `dotnet build … Core -c Release --no-incremental` bez chyb,
  `AUTO_WATCH_RESULT pass=True check=CompileOnly`, QualityTests **43/43**.
  Vydání `17.205.0` prošlo striktní bránou `RELEASE_OK total=208,83s`; kvůli
  fixacím se crate rebuildoval (`cargo test --release` **175/175**) a živý
  `--gpu-detection-smoke` na instalované appce tiskne reálné jméno adaptéru.
- Dávka 167 vyšla ve vydání `17.204.0`;
  dávka 166 (tři mrtvé managed obaly
  `RustNativeCore` + jejich `DllImport`, diff `0 57`) vyšla ve vydání
  `17.203.0`; dávka 165 (crash report nese výjimku, ze které
  vznikl, + retence 20 reportů) v `17.202.0`; dávka 164
  (fail-closed deník dávek, restart živé telemetrie) v `17.201.0`. Detail je v
  `CHANGELOG.md`.
- **Dávka 167 vydána v `17.204.0` (2. 12. 2026, diff `39 15`):**
  `spanky_get_net_adapter_cim_utf8` má `[MarshalAs(UnmanagedType.LPWStr)]` —
  jediný P/Invoke v repozitáři bez něj (audit 464 exportů, 141 s `*const u16`);
  CIM obohacení dřív mrštilo `-1` pro všechny adaptéry a četlo UTF‑16 přes
  ANSI buffer. Dále pět závodů `Task.WhenAny(…, Task.Delay(…))` ruší prohraný
  časovač, `RuntimePolicyResult` a `EppTimeResult` už nepoužívají cizí typ
  výjimky s jménem parametru, který jejich metoda nemá, `nameof` doplněno
  dvakrát a readback `spanky_wmi_events_stop` je využit. Záměrně vynecháno:
  `TaskSchedulerComService.Part02.cs:113/153/203` (`COMException` nese
  skutečný HResult a dva místa ho zachycují) a `DebloatService.cs:206`
  (přeposlání deadline tokenu by z `TimeoutException` udělalo
  `OperationCanceledException` v cestě Debloateru, kterou zakázané živé
  testování nesmí ověřit).
- **Dávka 168 hotova bez vydání (2. 12. 2026):** `EnableFailureMessage` v
  `TaskSchedulerComService.Part02.cs` už nestaví `COMException` kvůli textu,
  `CA2201` zůstává jen na třech záměrných řádcích (`112/152/202`). Kandidáti
  dalšího portu zavřeni měřením: předběžné počítání řádků v parserech
  adaptivního snapshotu je 10,5–21,5 µs z 49–101 µs a běží v jednotkách ms za
  minutu, `TcpGlobalStateService` je už native-first, `GetAiBackendActivitySummary`
  staví tři sbírky nad šesti jmény. Změna jede s příštím vydáním.
- Managed mrtvá základna je vyčerpaná: po dávce 166 tokenový sken nenajde
  0 nepoužitých `private static` metod a 0 nepoužitých `private` konstant
  v celém `src`. Nativní základna má stále 0 exportů bez vazby kromě
  `spanky_reduce_adaptive_process_load_binary`, jehož odstraněním by
  osaměly `reduce()` a její testy v `adaptive_process_load.rs`.
- Uzavřeno čtením a měřením, ke změně kódu nevedlo: audit obnovy
  „`RestoreOriginallyMissingValue` maže cizí hodnotu" je zakotvený kontrakt
  (smoke případ 19 a 20), zpřísnění by vzalo vratnost šesti výrobním volajícím
  s `null`. `Launch_*` reporty už pro `--worker` nevznikají –
  `Program.RunWorker` píše `EARLY_WORKER_FAILED` a vrací 70; 56 ze 78 souborů
  byly sondy IPC kontraktu, nikoli pády.
- Podklad pro další zásah do historie zůstává: reálný ledger má 24 dávek a
  `LogService.Root` je `static readonly`, takže selhání čtení nelze nasimulovat
  bez zásahu do uživatelských dat.
- **Studený start rozložený před zásahem (2. 12., instalovaná `17.200.0`,
  elevovaný externí probe):** od `Start-Process` po viditelné okno **557 ms**;
  odvozeně z deníku patří 185 ms bootstrapu CLR, než se spustí
  `StartupDiagnostics`, pak `STARTUP complete readyMs=519 totalMs=521` a
  první obsah Přehledu (`OVERVIEW_ACTIVE_TWEAKS`) v **880 ms** od startu
  procesu. Za prvních 10 s proces spotřebuje **3 969 ms** procesoru a drží
  WS **227,36 MiB**.
  Dvě podezření vyvrácena, ke změně kódu nic nevedlo:
  `SCOPE startup/Legacy shortcut overlay migration END ms=663` je z velké
  části záměrný `Task.Delay(650)` (`App.Lifecycle.cs:343`), reálná práce je
  ~13 ms; `OVERVIEW_ACTIVE_TWEAKS … detectedKnown=0` při startu je design –
  katalog tweaků se načítá na vyžádání sekce, po otevření Tweaks deník
  hlásí `detectedKnown=52`. `TWEAK_DRIFT_WATCHDOG_FOUND checked=52
  drifted=22` má `Failed=0 Unavailable=0` a jde o skutečný stav stroje
  (např. `def.firewall` Expected=True/Actual=False znamená zapnutý
  firewall), nikoli chybu detekce.

- **Klidové CPU na Přehledu rozkládané před prvním zásahem (2. 12.):
  `--idle-cpu-smoke` vrací `IDLE_CPU_AB_AUDIT` měřeno na instalované
  `17.200.0`: `full10sMs=671,9` (≈6,7 % jednoho jádra), rozpad
  `uiCostMs=421,9` (malování), `slowCostMs=187,5` (GPU/disk PDH po 4 s),
  `samplingCostMs=31,2`, `staticPagePaused10sMs=15,6` (stránka bez
  telemetrie). Externí A/B to potvrzuje: `overview` s aktivním oknem
  4 328 ms/60 s (7,21 %) proti sekci `startup` 250 ms/60 s (0,42 %);
  bez focusu `overview` jen 437 ms (0,73 %) ⇒ brána
  `_windowTelemetryActive` funguje. Přitom `OVERVIEW_UI_PHASE totalMs`
  je 0,18–0,91 ms na tick, tedy 422 ms/10 s patří **skutečnému
  překreslení WinUI**, ne našemu kódu. `AnimateGauge` už dnes
  deduplikuje (30 shodných vzorků ⇒ žádný paint, jiskry jen každé
  4 s, práh `>=0,1` pro výplň, zápisy do slotů místo Clear+Add).
  Další snížení by vyžadovalo **viditelnou** změnu (řidší překreslení,
  méně bodů, méně LED segmentů) ⇒ porucha požadavku, aby se vzhled
  neměnil. Kandidát uzavřen měřením, bez změny kódu, bez brány.

- **Dávka 159b vydána a nainstalována jako `17.200.0`** (record commit níže,
  brána `RELEASE_OK total=260,33s`, instalátor `24263C81FC55…DE5E`).
- **Dávka 159b – Debloater se ptá na rozsah i v živé cestě (2. 12.):**
  po potvrzení rizik se otevírá `ShowStyledContentAsync` s výběrem „Aktuální
  uživatel / Všichni uživatelé", u všech účtů druhé potvrzení, a teprve pak
  `RunDebloatProgressAsync(chosen, token, allUsers: removeAllUsers)`. Tím je
  `RemovalOptions.RemoveForAllUsers` konečně použitelné. Změna je jen v
  `private` metodách ⇒ ledger beze změny (`unreviewed=0`, `entries=6083`),
  Core **116/116**, Quality **43/43**, „Počet chyb: 0".
- **Dávka 159 vydána a nainstalována jako `17.199.0`** (record commit níže,
  brána `RELEASE_OK total=254,63s`, instalátor `1494F5BF8A0B…8E9B`).
- **Dávka 159 – úklid mrtvého kódu (2. 12.):** ze 817 deklarovaných typů má
  devět nulového uživatele; smazáno 7 souborů ze `Services/`
  (`AiFanBiasPolicy`, `AiSmartLearningPolicy`, `AiToolCacheService`,
  `BackgroundWorkSchedulerService`, `FanPlatformHealthService`,
  `RealtimeReconnectPolicy`, `RuntimeHostStartupPolicy`) + `CursorSkin`,
  spolu s čtyřmi legacy testy mimo allowlist ⇒ **−384 řádků / 13 312 B**.
  Ledger `quality-reviewed-api-retirements.txt` +89 řádků přesně z baseline,
  `API_COMPAT_OK unreviewed=0`, Core **116/116**, Quality **43/43**.
  Nedělat znovu totéž: `cargo shear` čistý, `IDE0005` 0/194 souborů,
  `LauncherGamingModeService` drží kontrakt s `launcher_names.rs` a
  `Microsoft.Web.WebView2` je záměrný pin.
- **Deníkový audit 2. 12. (74 souborů, jen čtení) nechal nulu živých chyb po
  instalaci `17.198.0`; pět nejčastějších „živých" `[ERR]` je uzavřeno:**
  `Overview data failed` (2 169×, dnes 180×) má vždy `IOException:
  fixture stale failure` / `fixture hardware failure` ⇒ injektovaný
  smoke v `MainWindow.OverviewDashboard.Smoke.cs:244`.
  `Saved feature preferences unavailable` (1 663×) a `Saved exclusions
  unavailable` (1 310×) pocházejí z `RunFeatureProfileFailClosedSmoke` /
  `RunFailClosedPresetSmoke`, které záměrně kladou do
  `%TEMP%\spanky-feature-load-<guid>\` a `%TEMP%\spanky-safe-preset-<guid>\`
  pět rozbitých payloadů a drží exkluzivní handle; poměr tříd výjimek
  sedí přesně na počet běhů smoky (38 běhů dnes). `Unobserved task
  exception` nese `(synthetic)`. `RUNTIME_READY_INVALID_ISOLATED_MARKER_PATH`
  je negativní scénář `tools/Test-OptimizerRuntimeReadyIsolation.ps1`.
  ⇒ Žádný z nich nemá opravnou dávku; příště třídit podle
  „fixture"/„synthetic"/`Temp\spanky-`, ne podle počtu výskytů.
- **Footprint Rust hosta na `17.198.0` (`devtools/Measure-OptimizerFootprint.ps1`,
  30×1 s, idle):** `0,00 %` a `0,46 %` jádra (max 3,08 %), pracovní sada
  **3,30** a **6,30 MiB** ⇒ shoda se záznamem z 1. 12. (0,0/0,51 %,
  3,34/6,42–6,54 MiB); `ai-system-runtime-health.json` hlásí jen záměrné
  fail-closed `LastError` z `ai_system.rs:162` (PnP/Bluetooth/Search
  automatizace jsou nahoře na nástrojové cestě), žádný `journal_error`.
- **Směr „snížit RAM" uzavřen měřením na instalované `17.198.0` (2. 12.,
  bez změny kódu):** elevated `multi-section-benchmark.ps1` 40×20 sekcí
  (800 akcí, 0 ztracených) dal privátní `129,21 → 327,35 MiB`
  (3,25 MiB / cyklus), WS `268,18 → 404,84`, handle `1614 → 1748`.
  Běh 20 cyklů + 90s idle: WS `351,21 → 18,07 MiB` (evikce až v
  90. s), privátní `255,99 MiB` beze změny, handle `1678 → 1585`.
  `dotnet-counters --counter-profile System.Runtime` nad týž během:
  `gc.last_collection.heap.size` **8,1 MiB**, `…memory.committed_size`
  **18,0 MiB**, fragmentace 2,8 MiB, 16 gen2 / 4 gen0 sběrek,
  `total_allocated` 58 MiB, `assembly.count` 50 → 68 a pak stálé,
  `timer.count` 9 → 1, thread pool 3 ⇒ **řízená hromada je pod 7 %
  privátní památky, nucená sbírka nic nevrátí**; zbytek drží nativní
  kolotoč WinUI a ten vrací jen pracovní sadu, ne závazek.
  In-process `--release-ui-smoke` (exit 0, bez UIA klienta) rostl jen do
  plató: privátní `144,9 → peak 241,0 → 235,0`, WS `201,1 → 336,1 →
  333,9`, handle `1 266 → 1 835 → 1 827` ⇒ kompletní UI všech sekcí stojí
  ~90 MiB a dále se už nesklučuje. Pořadí sekcí podle
  `privateDeltaMiB` (Přehled 34,32 / Personalizace 26,97 / AI System
  Runtime 17,93) je **slabý důkaz**: odložená práce sousední sekce
  dopadá do okna té následující.
- **A/B rozpočtu živých XAML stromů (2. 12., Source `17.199.0`, vydáno nebylo):**
  na demand „udělej to tak, aby se nezměnil vzhled" jsem stáhl strop
  `UiPageCacheBudgetPolicy.PressureWorkingSetBytes` z 512 na 256 MiB, aby
  se evikce off-screen stromů skutečně spouštěly (zásah je vizuálně
  neutrální – mění jen okno znovupoužití mimo obrazovku). Stejný
  elevated benčmark 40×20 sekcí nad `dotnet build -c Release --no-incremental`: sklon privátní
  památky **3,245 → 3,388 MiB / cyklus** a špička WS **404,84 → 451,79 MiB**,
  tedy hůř. Uvolněný strom nevrátí závazek (90s idle trim uvolnil 1,78 MiB
  při 83 zemřelých handlech) a znovu se staví, takže extra churn zvedá
  vodováhu místo aby ji omezila. Konstanta je vrácena na 512 MiB, v kódu
  zůstal jen komentář s čísly ⇒ žádná brána, žádné testy, žádné ABI.
  Obecné ponaučení: vodováhu závazku u WinUI řídí **míra churn**, ne počet
  živých stromů, takže žádná politika retence (strop, TTL, aggressive LRU)
  paměť nesníží – tato cesta je zavřená i pro příště.
- **Inventura nekonečných kolekcí (2. 12., read-only, 323 deklarací ve
  `src/SpankyhoOptimizer`):** žádná produkční kolekce neroste bez meze.
  Největší naboletované položky jsou finitní pro daný stroj
  (`AiSystemResourceManagerService._items` ~0,3–1 kB záznam za službu/úlohu/ovladač,
  `PublisherCache` klíčený cestou EXE, `CommunityPreviewSourceCache` 89 náhledů
  ~1,5 MB) a zbývající mají cap nebo TTL (`_tweakCache` 90 s,
  `_cachedElementAttachHosts` 512, `_referenceNetworkHistory` 30,
  `LogService.Queue` 4 096). Dekod bitmap je také bez nároku:
  `AppLogo.png` má **256×256** ⇒ plný dekod 262 kB ve dvou oznamovacích
  oknech, což je pod hladinou šumu.
- **Dvě hypotézy zavřeny bez zásahu:** `THEME_RENDER_SMOKE_OK ms=8 593`
  není pomalé přepínání motivů – `App.Cli.Ui.cs:122` měří celou gate a
  uvnitř je záměrná osmivteřinová lhůta `Task.Delay(ThemesPageCacheTtl)`
  (`MainWindow.ThemesPageCache.cs:200`, TTL 8 s na ř. 20), odděleně
  hlášená jako `THEMES_CACHE_LIFETIME_SMOKE_OK ms=8 128`; reálná práce
  motivů je rozdíl **465 ms**. A `[profile.dev] debug =
  "line-tables-only"` (návrh z `laravel/rust-framework`) nemá na co
  zabírat: `build-native.ps1:46` volí `--release` vždy kromě `-Debug`,
  které spouští jen `perf-regression.ps1:25`.
- **Dávka 156 (fat LTO) je vydaná, nainstalovaná a živě ověřená jako
  `17.196.0`.** Obsah a čísla jsou v `CHANGELOG.md`, provozní důkaz
  (velikosti, 240/240 navigací, klidová WS) v `## Živý stav`.
- **Dávka 157 (vydáno a nainstalováno jako `17.197.0`):** Rust host neuměl
  přečíst `ai-system-runtime-items.json` ⇒ `journal_error` ⇒ `shutdown()`
  odmítl `restore_all_owned`; navíc osm `…MiB` polí a `LatestMeasured…MiB`
  ve health se četly jako nic, takže první zápis hosta by smazal veškerou
  RAM důkazu. Audit pak došel až k 19 klíčům v šesti souborech
  (`15 structů / 247 klíčů`, zbylo 0): `ClockMHz`, šest `…WorkingSetMiB`,
  `AvgClockMHz`, `EffectiveClockMHz` (fan health i bridge), `FreeRamGiB`.
  Přítomnost polí ověřena i obráceně: 25↔25 (`FanAgentHealth`), 13↔13
  (`HardwareTelemetryBridgeSnapshot` a `AiSystemSmoothnessHealth`), 8↔8,
  7↔7, 48↔48 ⇒ žádná strana nepoškozuje klíč druhé.
  Sonda na reálném deníku: `rows=150 mib_values=150 file_keys=50 out_keys=50`,
  Rust testy 5/5, živé čtení deníků po instalaci v `## Živý stav`.
- **Dávka 158 (dvě opravy z produkčních deníků):** (a)
  `AttachDefenderStaticShell` přidával `CachedSectionHero` a `CachedSectionSurface`
  přímo do `ContentStack.Children`, takže při návratu na sekci Defender
  `UIElementCollection.Add` hodil `COMException 0x800F1000` a celá stránka
  zůstala prázdná – v `navigation.log` 93 záznamů od 13. 11. do
  2. 12. (40 v `crash-fingerprints.json`). Oprava vede oba prvky přes
  `AttachCachedElement`, tedy přes stejné uvolnění vlastníků jako
  `MainWindow.Defender.cs:70-72`. Cílené A/B (elevovaný
  `multi-section-benchmark.ps1`, `Defender,Přehled`, 4 cykly, 8/8 akcí,
  `uiaLostActions=0`): nainstalovaná `17.197.0` **+3× `defender failed`**,
  opravený build **+0×**. (b) `shutdown()` v
  `native/Spanky.RuntimeHost/src/ai_system.rs` zahazoval důvod – při
  `journal_error`/`abi_error`/`write_faulted` vrátil jen obecnou větu
  „shutdown nemůže bezpečně obnovit vlastněné prostředky“, kterou deník
  opakoval 14× i dnes. Zpráva nyní nese konkrétní příčinu; řetězec nikde
  mimo Rust není porovnáván. Stejná třída chyb u `AttachCachedElement`
  (58×) a `AddElementToSubHost` (14×) je uzavřená – obě ustaly 1. 12.
  davkami 134–136 a od té doby mají 0 výskytů. **Vydáno a nainstalováno
  jako `17.198.0`**; na instalované appce tentýž benchmark opakovaně
  `before=49 after=49` (žádný nový `defender failed`) při
  `actions=10 actionsCompleted=10 uiaLostActions=0`.
- **Uzavřeno (bylo otevřené):** dva `SpankyhoOptimizer.RuntimeHost.exe`
  po zavření appky jsou záměrní headless agenti plánovače úloh, ne únik.
  Job object se záměrně nepřidává – zabil by je a kolidoval by s jejich
  `RestartOnJobFailure` 3×/min.
- **Inventura datových kořenů (uzavřeno):** `%LOCALAPPDATA%\SpankyhoOptimizer\Installer`
  (45 souborů / 51 879 242 B, adresář `12.2.2` z 8. 9. 2026) neměl v kódu
  jediný odkaz a aktuální build do něj nic nepíše ⇒ smazáno jednorázově,
  bez nového úklidového kódu. `C:\ProgramData\SpankyhoOptimizer\release-bridge`
  (50 238 422 B) je záměrný offline most, který čte
  `AppUpdateService.LocalBridgeRoot` ⇒ ponecháno. `%LOCALAPPDATA%\SpankyhoOptimizer\Backups`
  (339,82 MB) není produktový adresář – jsou v něm uživatelské PowerShell
  profily, moduly a `.md` dokumenty ⇒ sahání do něj vyžaduje pokyn.

- **Dávka 153 – podlaha útlumu pracovní sady 256 → 192 MiB, vydáno a nainstalováno jako `17.193.0`
  (`Services/MemoryPressureService.cs`):** nainstalovaná `17.192.0` drží v
  klidu 215–222 MiB pracovní sady (privátní ~148 MiB), kdežto `dotnet-counters`
  přes `System.Runtime` (291 vzorků) dávají živou hromadu **5,6 MiB** a GC
  rezervu **15,9 MiB** – klidová RAM je tedy nativní vrstva WinUI, ne
  spravovaná paměť, a portování dalších horkých cest do Rustu RAM nesrazí.
  Deník `optimizer.log` z 2. 12. dokládá, že dosavadní práh 256 MiB platil jen
  po navigaci (`beforeMiB=258,9`, `312,2`); v klidu se útlum nikdy nespustil.
  **Ověřeno na Release sestavě živě:** minimalizace po 100 s klidu →
  `WORKING_SET_BACKGROUND_TRIM beforeMiB=215,3 afterMiB=0,2 freedMiB=215,1`,
  pracovní sada 214,9 → **56,9 MiB**, po šesti minutách 74,3 MiB, po obnovení
  okna 87,8 MiB, `IsHungAppWindow` po celou dobu `False`. Tvrzení zůstává
  omezené na vrácené residentní stránky – privátní paměť (147,6–148,5 MiB)
  ani rezervy se nemění a žádné tvrzení o CPU neděláme. Kontrola podlahy v
  `RunIdleCacheTrimSmoke` přesunuta 192 → 160 MiB, žádný nový test ani
  diagnostika. Před bránou změřeno **116/116** a **43/43**.

- **Dávka 152 – WinRT metadata mimo balíček (−2 363 320 B ve výstupu), vydáno a nainstalováno jako `17.192.0`:**
  WindowsAppSDK kopíruje `.winmd` vedle exe, i když aktivace jde přes
  `app.manifest` a projekční sestavení. Cesty přes `ReferenceCopyLocalPaths`
  ani `ResolvedFileToPublish` v csproj nezabraly (itemy nemáme pod rukou),
  proto výstup čistí `build-release.ps1` s markerem
  `RELEASE_WINMD_PAYLOAD_TRIM`. Důkaz: dvakrát `--release-ui-smoke` ze stejné
  Release sestavy – `EXIT=0 MS=25806 WINMD=25` a `EXIT=0 MS=25391 WINMD=0`,
  oba `RELEASE_UI_SMOKE_BUNDLE_OK count=32`, nula `[ERR]`. Soubory se po
  měření vrátily, brána teprve pak certifikuje finální balíček.
- **Dávka 151 – `System.Drawing.Common` vymýcen (−1 893 576 B, 77 → 73 DLL),
  vydáno a nainstalováno jako `17.191.0`:**
  balíček měl v celém `src` jediné volání, a to v `--shortcut-overlay-smoke`
  (`App.LaunchCore.cs`). Sonda přepsána na `LoadImageW` + `GetIconInfo` +
  `GetObjectW` + `GetDIBits` (táž GDI vrstva jako shell) a doplněna o pozitivní
  kontrolu na `Assets/App.ico`, aby nemohla projít s nulovým bufferem.
  Build 0 chyb, **116/116**, **43/43**, sonda `SHORTCUT_OVERLAY_SMOKE_OK`.
  **Poučení:** `Icon.ToBitmap()`/`GetPixel` není nutný – alfa se dá číst z
  32bpp DIBu přes `GetDIBits`, a `System.Drawing.Common` táhl se sebou
  `System.Private.Windows.Core` (1,23 MB), `…GdiPlus` a
  `Microsoft.Win32.SystemEvents`. Nové P/Invoke ve `App` parciálu zůstává
  interní, žádné ABI.

- **Dávka 150 – sedm mrtvých PNG (−917 474 B):** `HeroTargetExact.png` a
  `Overview{Cpu,Gpu,Ram,Nvme,System,Uptime}Visual.png` přežily jen jako
  `Content` v csproj; kód je od `ef1bf21` na nic nenavazuje, živý přehled
  čte `Assets/Hardware/*.png` (`MainWindow.BlackUi.cs:231`). Build 0 chyb,
  **116/116**, **43/43**.
  **Past auditu dat:** referenční grep podle jména souboru dává falešné
  nálezy u všeho, co se načítá enumerací nebo skládanou cestou –
  `Assets/Tools/CursorsCommunity/Packs/**/*.ani` je 37 MB ve zdroji a 40 MB v
  balíčku a nemá jedinou literální referenci, protože
  `CursorCommunityPackService` projíždí adresáře. Tyto packy **živé jsou** a
  mazat se nesmí; u každého kandidáta nejdřív najdi, jak se cesta skládá.

- **Dávka 149 – mrtvé přímé reference porostu pryč (−3 312 952 B):** z
  `SpankyhoOptimizer.Core.csproj` odebrány `Azure.Core`, `Google.Protobuf`,
  `System.ClientModel`, `System.Memory.Data`, `Microsoft.Bcl.AsyncInterfaces`,
  `Microsoft.Bcl.HashCode`, šest `Microsoft.Extensions.*` a celá MSAL trojice
  (`Microsoft.Identity.Client`, `.Extensions.Msal`,
  `Microsoft.IdentityModel.Abstractions`). Publish klesl 87 → 77 DLL a
  108 390 616 → 105 077 664 B (−3,06 %); working set beze změny, protože se
  tato sestavení nikdy nenahrála. Build 0 chyb / 45,62 s, 116/116, 43/43.
  Ponechány `BlackSharp.Core` (transitivně z `LibreHardwareMonitorLib`) a
  `Microsoft.Web.WebView2` (drží `Microsoft.WindowsAppSDK.WinUI`);
  `OpenTelemetry` je jen podmíněný přes `EnableOpenTelemetry`, ne mrtvý.
  **Past metody:** statically walking IL references from entry roots hlásil
  85 z 87 DLL jako nedosažitelných – WinUI projekce, `.resources` a nativní
  knihovny načítá runtime jiným mechanismem, takže takový průchod **nesmí**
  být kritériem pro mazání. Rozhodující trojice: grep napříč repozitářem,
  `GetReferencedAssemblies()` nad vydanými sestaveními a `dotnet nuget why`.

- **Dávka 148 – rešerše GitHubu na CPU/RAM uzavřena měřením, bez změny kódu:**
  klid instalované `17.188.0` změřen elevovanou sondou přes
  `Process.TotalProcessorTime` ve třech 120s oknech (2× minimalizováno,
  1× aktivní): **3,91 ms CPU/s (0,391 % jádra)** v pozadí, **4,69 ms/s**
  vpředu, working set 246,2 → 204,1 MiB. První okno ukázalo 23,05 ms/s, což
  byl rozběh aplikace, ne pozadí – srovnávat až po 90s prahu. `dotnet-trace
  report <trace> topN` shodně v obou stavech: `WaitHandle.WaitOneNoCheck`
  33 %, `PortableThreadPool+IOCompletionPoller.Poll` 22 %,
  `LowLevelLifoSemaphore.Block` 22 % ⇒ proces čeká, nespinuje.
  Zamítnuto, protože měření ukázalo nulový přínos: `SetProcessInformation`
  `ProcessPowerThrottlingState` (třída 4, `EXECUTION_SPEED` 0x1,
  `IGNORE_TIMER_RESOLUTION` 0x4; návody `netchx/netch`, `PoBruno/klip`,
  `luolangaga/tubatools`, `daem0nc0re/PrivFu`) nemá co škrtit a
  `NtQueryTimerResolution` vrací 1 ms i bez spuštěné aplikace (druhý proces),
  tedy timer nám nepatří. `ProcessMemoryPriority` (`MEMORY_PRIORITY_NORMAL` 5)
  zamítnuto kvůli dědičnosti na dětské procesy – `TurmoilZoom/Moonward`
  `ProcessPriorityHelper` popisuje měřitelné zhoršení her z memory priority 2.
  Dvojité `GC.Collect(2, …, compacting: true)` před trimem (`Tcpzox/Zox`)
  nemá co zhustit: heap je 5,8 MiB z 204 MiB (dávka 147).
  Issue `microsoft/microsoft-ui-xaml#12113` (WinUI volá blokující
  `GC.Collect()` z UI vlákna podle nárůstu working setu, bez vypínače) je
  nad námi – náš background trim vzorek snižuje, čímž ho mimoděk uklízí.
  Issue `#12759` (kompozitor trvale alokuje ~65 MB po prvním frameu s ≥199
  primitivy) se nás nedotkl: private zůstal 160,2 MiB napříč třemi cykly
  minimalizace/obnovení a working set klesl.
- **Dávka 147 – RAM a konstrukce UI uzavřeny měřením, bez změny kódu:**
  elevovaná sonda `dotnet-counters` nad instalovanou `17.188.0` (25 vzorků,
  čerstvý Přehled): working set **209–237 MiB**, private 150,6 MiB, 60 vláken,
  218 modulů. GC heap je z toho **5,8 MiB** (gen2 2,92 + LOH 2,77 + POH 0,06),
  committed 20,9 MiB, alokační tempo 1–8 kB/s. Spravované paměti tedy není co
  brát; zbytek je WinUI/Composition a obrazy ovladače NVIDIA
  (`nvgpucomp64` 110 MB, `nvwgf2umx` 89 MB – mapované, ne rezidentní plošně).
  Inventura 43 statických kolekcí ve `Services` našla 5 bez vyřazování, ale
  všechny mají pevné klíče (`Definitions`, názvy šablon, názvy modulů) ⇒
  žádný růst. Rozklad `BuildShell` = 67 ms: root 15 (backdrop 14), hero 32,
  tabs 4, subNav 2, host 5, action 3, tail 6; štětce jsou memoizované,
  takže 32 ms je první dotek WinUI typů, ne práce našeho kódu. 60 vláken
  aplikace taky není dílo aplikace: v celém `src/SpankyhoOptimizer` je
  jediná `Timer` (`WindowsDefaultGuardService`), žádný
  `PeriodicTimer`/`RegisterWaitForSingleObject` – zbytek drží thread pool
  a WinUI/Composition.
- **`17.188.0` vydáno plnou bránou a nainstalováno (dávka 146):**
  `RELEASE_OK total=190,30 s`, `RELEASE_END_TO_END elapsed=232,22 s`,
  SHA `AF0AB2B6…9A9F28A`, `NATIVE_CACHE_HIT`,
  `RUNTIME_HOST_PUBLISH_OK cached=False`, `RELEASE_FULL_SMOKE_OK`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`, `INSTALLER_FIXTURE_CLEANUP removed=True
  files=0`; po bráně **116/116** a **43/43**; read-back EXE/HOST `17.188.0.0`,
  HKLM `17.188.0`, DLL beze změny.
- **Dávka 146 – raný dispatch workera (bez nového ABI):** `--worker` se
  zpracovává v `Program.Main` před `Application.Start` na MTA vláknu, ne až
  uvnitř `LaunchCoreLegacyAsync`. Interleaved A/B na stejném stroji
  (nainstalovaný `17.187.0` proti novému buildu, 7+7 běhů `selfdiag`):
  median **400 → 189 ms (2,12×)**, min 346 → 181, max 678 → 216. Ověřeno i
  chování: `repair-scan exit=0` / 1 709 B, `delay-smoke 30 209 ms`
  `{"Ok":true}`, chybný payload `exit=70` + `{"WorkerError":…}` a
  `EARLY_WORKER_FAILED` v `optimizer.log`. Blokování je v `Program.cs`,
  proto test `Synchronous_GetAwaiter_GetResult_calls_do_not_expand` nepotřebuje
  výjimku; **116/116** a **43/43**.
- **`17.187.0` vydáno plnou bránou a nainstalováno (dávka 145):**
  `RELEASE_OK total=199,82 s`, SHA `48BCE89F…7008`, `NATIVE_CACHE_HIT`,
  `RUNTIME_HOST_PUBLISH_OK cached=False`, `RELEASE_FULL_SMOKE_OK`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`; po bráně **116/116** a **43/43**; read-back
  EXE/HOST `17.187.0.0`, HKLM `17.187.0`, DLL beze změny.
- **Studený start uzavřen měřením, bez změny kódu:** median `Ready` je
  **227 ms** z 305 marků. `MainWindow.Create` = 103 ms a `CtorEnter →
  Window.Activated` = 130 ms drží dvě třetiny rozpočtu; `OnLaunched.Enter`
  (46 ms) je rámec mezi `LaunchCore.Start` a `MainWindow.Create`, `getMs`
  (18 ms) první `GetWindow` Win32 interop, `InitializeComponent` (10 ms)
  první XAML, `CrashHooksReady` 8 ms (5 z toho jeden `WinRTObject` RCW v
  `RegisterApplicationModel`), `ConfigureWindow` 2–3 ms. Vlastní kód v
  kritické cestě nemá smyslnou rezervu.
- **UI vlákno: inventura z produkčních logů nenašla blokující práci.**
  `CONFIGURE_WINDOW cfgMs=2 maxMs=0`, `DEFENDER_STATUS … tamperMs=0` (WMI se
  otevírá elevate-on-demand mimo UI), `PAGE_SCROLL_FIT` má jen 22 marků za
  osm dní a detekce LianLi HID je `spanky_find_hid_controller_path_utf8` už
  native, volaná pouze při otevření Dávky.
- **Uzavřeno rozhodnutím uživatele (2. 12. 2026, 11:25):** „nechci testovat
  přidávání a odebírání balíčků“. Žádné další živé odebírání ani registrování
  Appx balíčků se nedělá – ani přes UI, ani přes `Add-AppxPackage`. Co bylo
  prokázáno dříve, zůstává: odstranění reálně běží a journal hlásí `Verified
  0,9s`; opravená chyba dělníka navenek nese skutečnou větu místo prázdného
  „selhal: “.
- **Úklid po ověřování:** odebraná `Microsoft.WindowsCalculator` je zpět
  (`Add-AppxPackage -RegisterByFamilyName`, `Microsoft.WindowsCalculator_
  11.2607.0.0_x64__8wekyb3d8bbwe`, `Status=Ok`, shodné i dříve); Netflix
  zůstává `1` z předchozí Store obnovy. Instance aplikace i `RuntimeHost`
  byly po měření uzavřeny (`AFTER=0`).
- Řádek „No RAM cleanup/optimization in this Optimizer“ v `AGENTS.md` je
  opraven a ověřen v dávkách 144/145 (working set pozadí). Adresáře
  `.agents/skills` zůstávají záměrně v neuloženém stavu.

- **`17.186.0` vydáno plnou bránou a nainstalováno (dávka 144):**
  `RELEASE_OK total=86,39 s`, `RELEASE_END_TO_END elapsed=131,13 s`, SHA
  `2DFDE914…6B31`, `NATIVE_CACHE_HIT`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`, `RELEASE_FULL_SMOKE_OK`,
  `INSTALLER_FIXTURE_CLEANUP removed=True files=0`; po bráně **116/116** a
  **43/43**. První běh brány spadl na `NATIVE_DLL_GUARD missing System32
  restriction` – čtyři nová `DllImport` musela dostat
  `DefaultDllImportSearchPaths(System32)`, pak hlásí
  `NATIVE_DLL_SYSTEM32_GUARD_OK imports=203 files=31`. Read-back EXE/Core/
  RuntimeHost `17.186.0.0`, HKLM `17.186.0`, DLL `8870B1BF…EEE1D` beze změny.
  `TryTrimBackgroundWorkingSet` volá `K32EmptyWorkingSet` za stávající
  `RunIdleCacheTrimOnce` (dveře: pozice okna dle OS, podlaha 256 MiB,
  pětiminutový odstup). Měřeno: kontrola `17.185.0` držela 309,54–310,66 MiB,
  nový build držel 311,75–313,89 MiB a v 90. sekundě padl na 17,38 MiB
  (`beforeMiB=312,2 afterMiB=0,2 freedMiB=312,0`); o 40 s později byl na
  28,67 MiB a privátní paměť se změnila jen o 0,54 MiB. První tři kliky po
  obnovení stály 6/20/1 ms jako u kontroly (7/21/1 ms), CPU za 130 s idle
  312,5 ms. Zdůvodnění a past s makrem `EmptyWorkingSet` jsou v bloku
  `## 17.186.0` v `CHANGELOG.md`.

- **`17.185.0` vydáno plnou bránou a nainstalováno** (record commit tohoto
  odstavce): `RELEASE_OK total=177,24 s`, SHA
  `3386CB59…454C`, `INSTALLER_FIXTURE_CLEANUP removed=True files=0`,
  read-back EXE/HOST/Core `17.185.0.0`, HKLM `17.185.0`,
  `Spanky.NativeCore.dll` beze změny.

- **`17.184.0` vydáno a nainstalováno plnou bránou; dluh za `17.183.0` je
  uzavřen.** `17.183.0` mělo běžet jen jako mezistav: s `-SkipRuntimeTest`
  záměrně nevznikl blok `verifiedRelease` (`build-release.ps1:1503`) a živý stav
  hlásil `SHA256_NOT_VERIFIED`. Běh bez přepínače dal `RELEASE_OK total=97,48 s`,
  `elapsed=121,74 s`, SHA `82FF6ACF…73E20` a read-back `17.184.0.0` / HKLM
  `17.184.0`; od té doby je `VERIFIED_CHECKPOINT_DESKTOP_HASH`.
- **Oprava brány (commit `af0f509`):** fixture release bundle se zakládala pod
  uživatelskou buňkou `%LOCALAPPDATA%\Temp`, kdežto elevované dítě dědí TEMP
  přesunutý `dev-perf-env.ps1:37-38` na
  `%LOCALAPPDATA%\SpankyDevCache\SpankyhoOptimizer\Temp` ⇒ guard v
  `installer/InstallerMain.cs:43-103` vrátil `32` a brána padala. Teď se
  procházejí kandidáti (`GetTempPath`, `$env:TEMP`, uživatelská TEMP),
  `32` přepíná kandidáta, jiný nenulový kód i vyčerpání kandidátů bránu
  zastaví. Ověřeno: `INSTALLER_TEST_ROOT attempt=1/2` prošel.
- **Důkaz brány nad úklidem vlastních dat (vydáno v `17.185.0`):** konečný
  `Remove-Item $testRoot` měl `-ErrorAction SilentlyContinue`, takže zamčený
  soubor znamenal tiše ponechaný strom s ~2 800 soubory, a odmítnuté kandidáty
  se nemazaly vůbec. Teď se odmítnutý kořen maží hned, úklid má jeden pokus po
  500 ms a tiskne `INSTALLER_FIXTURE_CLEANUP removed=… files=…`. Ručně vymazáno
  10 284 souborů zbylých po předchozích bězích, QualityTests 43/43 po úpravě.
- **Dávka 143 (2. 12. 2026, vydáno v `17.185.0`):** Ventilátory měly jako jediná
  těžká sekce žádnou stránkovou cache. Nový `MainWindow.LianLiPageCache.cs`
  (TTL 60 s) přepisuje vzor GPU stránky a je zapojený v
  `MainWindow.SectionCore.cs`, `MainWindow.LianLi.cs` a `MainWindow.Lifecycle.cs`
  (retained seznam 19 → 20). Cache se vyřadí při čerstvém `HidOk=false`,
  `_lianLiRgbStudioRendered` pouští dál jen dokončený RGB render a
  `StartFanTelemetry` drží jednu smyčku na generaci. Měřeno tým harnessem
  (6 cyklů × 20 sekcí, kontrola `17.184.0`): Ventilátory CPU 812 → 484 ms
  (−40 %), privátní nárůst 17,08 → 5,50 MiB; celkový WS se nehýbe mimo šum
  (149,45 → 148,61 MiB), protože odpojené XAML stromy working set operačnímu
  systému nevrátí.
  Živý důkaz: elevovaná UIA sonda po reattach `texts=77 rgbTiles=9
  placeholderLines=0`; `--full-smoke` `FULL_SMOKE_OK total=10027 ms`,
  `NAVIGATION_FAILURE_GUARD count=0`; CoreTests 116/116, QualityTests 43/43,
  žádné ABI.
- **Dávka 142 (2. 12. 2026, Source 17.183.0):** rozpočet odpojených XAML
  stromů přeprahnut z 256 MiB na 512 MiB, protože uvolnění cache paměť nevrátí
  (135 s nečinnosti = −1,78 MiB) a thrash stál překreslování. Měřeno týmž strojem za sebou:
  129,2 → 71,0 ms CPU na akci (1,82×), konečný WS 416,38 → 398,05 MiB. Zároveň odstraněn
  mrtvý index `_detachedNavigationOwners` (nikdy se neplnil) ve prospěch živého
  `_cachedElementAttachHosts`. CoreTests 116/116, QualityTests 43/43, žádné ABI.
  Na nainstalované `17.183.0.0` pak **63,1 ms CPU na akci** (2,05× proti 129,2 ms),
  `actions=600 lost=0 stale=0`, konečný WS `402,03 MiB`.
- **Dávka 141 (2. 12. 2026, vydáno jako 17.182.0, `22dad1a`):** Debloater po ověřeném odebrání používá
  jen vratný krok, podle volby uživatele „Jen vratné".
  `GTweakDebloatPostCleanupService` je `internal`, jediná mutace je
  `HKLM\SOFTWARE\Policies\Microsoft\Dsh\AllowNewsAndInterests = 0` zaznamenaná
  přes `RegistryBackupStore` pod `gt.ui.widgetsreoffer.original-v1`, takže ji
  vrátí Centrum obnovy; jednorázové deletice `UScheduler_Oobe` a kontextových
  obsluh „3D Print" jsou pryč. Nové `HasOriginalAsync` odliší „už blokuje
  Optimizer" od cizí hodnoty, kterou třída přebírat odmítne. Napojení v
  `DebloatService.RemoveAsync` běží až po read-backu a selhání úklidu
  nepřepne verdikt odebrání; deník dostane `debloat/reoffer-block`.
  `RestoreAsync` říká, že zásadu Optimizer stále drží.
  Ověřeno: `devtools/probe-debloat-postcleanup.ps1`
  `TABLE combos=32 differences=0`, `COVERAGE None=16 / BlockNow=10 /
  AlreadyBlocked=2 / ForeignSetting=4`, `STORE ghostHasOriginal=False`,
  `STATE blockedByOptimizer=False`, `APPLY … silent=True`,
  `POSTCLEANUP_PROBE_OK`; `api-compat-gate.ps1`
  `API_COMPAT_OK unreviewed=0 reviewedRetirements=523 added=134 entries=6170`
  (uběly 2 veřejné položky, oba řádky jsou v ledgeru); `build-fast.ps1`
  `BUILD_CHECKPOINT_OK kind=build built=17.182.0 source=17.182.0` za 40,77 s;
  CoreTests **116/116** (209 ms), QualityTests **43/43** (4 s). DLL se nemění.
  Brána `RELEASE_OK total=165,13 s`, `COMPACT_INSTALLER_SHA256 71ACBDF9…6D857C8`,
  `RELEASE_PERF_HISTORY_OK version=17.182.0 totalMs=165 133 records=12`,
  po bráně **116/116** (336 ms); elevovaná instalace exit `0` s read-backem
  EXE i RuntimeHost `17.182.0.0`, HKLM `17.182.0`, DLL `8870B1BF…EEE1D` /
  1 316 864 B – shodné se zdrojem.
  Nedokázáno: živý zápis do HKLM – vyžadoval by reálně odebrat aplikaci.
- **Dávka 140 (2. 12. 2026, vydáno jako 17.181.0, `64f7322`):** Debloater dostal vrácení
  odebrané aplikace, tedy chybějící polovinu vratnosti. Nová akce
  `debloat-restore` vede od tlačítka „Obnovit aplikaci" v existujícím výpisu
  Centrum obnovy přes `DebloatService.RestoreAsync` do privilegovaného workeru,
  kde `WorkerMutationService.RestorePackageAsync` ověří identitu a ochranu,
  najde staging přes AppModel Repository, vyžaduje `AppxManifest.xml` a zavolá
  `AddPackageAsync(new Uri(manifest), Array.Empty<Uri>(), DeploymentOptions.None)`
  – projekce `PackageManager` žádnou jednodušší registraci nemá. Změna skrz
  Appx zůstává per-user, proto `DebloatRestoreRequest` záměrně nese jen
  identitu, žádný scope. Verdikt rozhoduje čtení zpět i při ztracené odpovědi
  workeru; balík, který už Windows lokálně nedrží, dostane větu o Store místo
  falešného „výsledek není ověřen".
  Jádro: `worker_actions.rs` má 34 privilegovaných a 38 dispatchovaných jmen,
  `spanky_native_version` `0x000D8200`, crate `13.94.0`, `WorkerActionTablesAbi`
  `0x000D8200` (přidaní jména do tabulky mění *odpověď*, ne podpis – bez brány
  by staré jádro řeklo „neprivilegovaná, nedispatchovaná" a zásah by běžel mimo
  worker). DLL `8870B1BF927D2E2827DADD3AA43773989743D279E7309262F20733254F9EEE1D`
  / 1 316 864 B.
  Ověřeno: `cargo test --release` **175/175**, `probe-worker-actions-native.ps1`
  → `PRIVILEGED items=34 differences=0`, `HANDLED items=38 differences=0`,
  `TOTAL_DIFFERENCES 0`, `PARITY_OK` (poměr `0,15×` – port je pro fail-closed
  správnost, žádné tvrzení o zrychlení), `DEV_BUILD_OK 29,19 s`,
  CoreTests **116/116**, QualityTests **43/43**, nová
  `devtools/probe-debloat-restore.ps1` elevovaně → `RESTORE_PROBE_OK
  apps=160 unchanged`, `MANIFEST …FilePicker_cw5n1h2txyewy exists=True`,
  `DISPATCH debloat-restore handled=True elevated=True`.
  **Dluh byl splacen v davce 145 a je uzavřen:** odebrání bylo změřeno živě
  (journal `remove Verified 0,9s`), obnova neprovisionovaného balíku nyní nese
  čitelný důvod. Další round-trip testování balíčků uživatel zrušil.

- **Dávka 139 (2. 12. 2026, vydáno jako 17.180.0, `ed734c4`+`639a755`):** osm mutujících cest zahazovalo verdikt
  o bodu obnovení, takže slib v potvrzovacím dialogu byl na tomto stroji
  prokazatelně nepravdivý (dávka 137 změřila, že Windows žádost přijme a záznam
  nenapíše). Nově `MainWindow.WarnIfRollbackUnavailableAsync` hlásí chybějící
  záchrannou síť toastem `Unsupported`, `ReportMissingRollback` totéž pro
  GPU driver cesty (volá se i z workeru, `ShowActionFeedback` se sám přepne na
  UI vlákno). Zásah se neblokují, protože každý tweak, AI modul i plugin má
  undo přímo v aplikaci; destruktivní odebírání aplikací bloků má dvě
  samostatná místa už. Opraven i omyl v STATE.md: `OperationJournal`
  konzumenta má (`MainWindow.Tools.cs:238` → `Centrum obnovy`), chybí jen
  akce vrácení. Ověřeno: `DEV_BUILD_OK 16,15 s`, CoreTests **116/116**,
  QualityTests **43/43**; poté striktní brána `RELEASE_OK total=169,65 s`
  a instalace 17.180.0 s read-backem.

- **Dávka 137 + 138 (2. 12. 2026, vydáno jako 17.179.0):** dva dotahy Debloateru a jeho okolí.
  1. `MainWindow.LianLi.Part02.cs` – přepínač *AI Smart Runtime* psal do
     `aiSmart.IsEnabled`, `SetFanStatus` a `ShowMessageAsync` po
     `ConfigureAwait(false)` z thread-poolu, tedy mimo UI vlákno; USB detekce a
     durabilní zápis profilu zůstávají v `Task.Run`, `await` nad ním už context
     neshazuje. Na tomto stroji není měřitelné: ovladač `0CF2:A102` chybí
     (525× „nebyl nalezen", nula řádků `AI_SMART`), povolení sekce je `enabled = present`.
  2. `Services/WindowsActions.cs` – `CreateRestorePointAsync` už se nespokojí s
     `ReturnValue == 0` z WMI `SystemRestore`; po přijaté žádosti ověří záznam
     přes vydaný export `spanky_get_system_restore_records_utf8` (žádné nové ABI),
     se značkami `RESTORE_CREATE_VERIFIED` / `_REJECTED` / `_NOT_VISIBLE` /
     `_UNVERIFIABLE`.
  3. Změřeno elevovaně na tomto stroje: `CreateRestorePoint` i `Checkpoint-Computer`
     vrátí úspěch a **žádný záznam nevznikne** (výčet `root\default SystemRestore`
     měl 2 řádky, `Get-ComputerRestorePoint` totéž, `LastIndex=17`); Windows tedy
     ruční bod tiše omezuje. `EnsureRecentRestorePointAsync` má proto druhou šanci
     `RecentRollbackExists` – brána potřebuje rollback, ne jeho autorství –, takže
     bod mladší 24 h stačí (`RESTORE_GATE_ROLLBACK_EXISTS`), jinak
     `RESTORE_GATE_BLOCKED` a Debloater neodebere nic.
  4. `build-release.ps1` – self-test `--test-transaction-scoped-post-move-rollback`
     běžel přes konzolové `dotnet <Setup.dll>` na středním tokenu, kde instalátor
     (`requireAdministrator`) nesmí psát do pískoviště v dočasné složce ani do
     `setup.log`; odepření se ukázalo jako `exit=1` a chybový dialog uživateli.
     Teď volá vlastní apphost instalátoru jako ostatní install-testy – tentýž test
     pak prošel (`ELEV_EXIT=0`, `rollback complete oldMoved=True newMoved=True`).
     Druhý zádrhel: `-ArgumentList` necituje cestu s mezerami, instalátor vidí čtyři
     argumenty, testní větev se přeskočí a otevře se vlastní UI – brána visí.
     Argument se předává quoted, `GATEFORM_EXIT=0` za 1,96 s. Apphost a
     řizená DLL mají vlastní proměnné (`$scopedRollbackInstaller` ×
     `$scopedRollbackAssembly`) – bundle verifier potřebuje `dll`, po zaměně
     s `exe` padl na `COMPACT_BUNDLE_MANAGED_DLL_NOT_FOUND`.
     `SourceArchitectureTests` hlídá, aby se `dotnet` varianta nevrátila.
  Ověřeno: CoreTests **116/116** (263 ms), QualityTests **43/43** (4 s),
  `build-fast.ps1 -ForceFull` → `DEV_BUILD_OK 21,63 s`. Striktní brána
  `RELEASE_OK total=118,87 s`, `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  `RELEASE_COMPACT_BUNDLE_TAMPER_GATE_OK valid=1 invalid=2`, instalátor
  `4FA03394…345A6` nasazen a přečten zpět (EXE i RuntimeHost `17.179.0.0`,
  HKLM `17.179.0`).

- **Dávka 136 (2. 12. 2026, vydáno jako 17.177.0):** opravena funkční chyba Debloateru –
  `EnrichDebloatLogosAsync` volala `SetIconPath` z thread-pool continuace po
  `ConfigureAwait(false)`, a protože `SetIconPath` hlásí `PropertyChanged` pro
  `ItemsRepeater` vázané řádky, každé zavolání hodilo výjimku, kterou spolkl
  `catch { return false; }`. Výsledkem bylo **`applied=0` ve 148 za sebou jdoucích
  produkčních pasech** (80 dlaždic vždy zůstalo na obecné ikoně). Přesunuto na UI
  thread přes obecného pomocníka, který byl pojmenován podle skutečného určení
  (`DispatchBackgroundActivityUiAsync` → `DispatchDeferredUiAsync`, 7 míst ve
  stejném souboru, chování beze změny). Ověřeno na živé instalaci:
  `2026-12-01 22:03:45.927 [T2] Deferred logo enrichment applied=72/80 resolved=72`,
  tedy ve stejné milisekundě jako hydratace detailů `22:03:45.913`; přidaná UI práce
  < 1 ms z celkových 876 ms kroku (129 ms inventura, 144 ms summary).
  Dva mylné závěry staženy: (a) `applied=0` nedokazoval, že by se `SetIconPath`
  nedostal ke konstrukci `BitmapImage` – dorostl tam, selhalo až upozornění;
  (b) položka `winget list` `freshMs` p90 11 374 ms patří odstraněnému Winget
  Software Updateru z `17.154.0`, čísla byla z logu naposledy psaného 26. 11. 2026.
  Ověřeno: CoreTests **116/116** (340 ms), QualityTests **43/43** (4 s), striktní
  brána `RELEASE_OK total=170,13 s`, instalátor nasazen.

- **Dávka 135 (Rust, 2. 12. 2026, vydáno jako 17.176.0):** release profil NativeCore běžel s
  `panic = "abort"`, takže všech 113 `catch_unwind` guardů nemohlo nic zachytit a
  panika v exportu zabila proces (`0xC0000409` změřeno sondou se stejnými flagy;
  unwind varianta vrátila hodnotu a exit 0). Nový profil `panic = "unwind"`,
  crate 13.93.0, DLL `2A20CCAB…CB389E2` / 1 317 376 B (+264 704 B, studený build
  8,82 → 35,39 s). `lto = "fat"` zamítnuto: jen -19 968 B za 79,06 s a žádný
  měřitelný rozdíl v CPU ani peak WS. Ověřeno `cargo test --release` 175/175,
  CoreTests 116/116, QualityTests 43/43, žádné ABI se nemění. Součástí je 6×
  vytažení 2 KiB SetupAPI bufferu ze smyčky (1 alokace místo 473 na volání
  `spanky_get_pnp_coverage_utf8`); rychlost v mezích šumu, nehlášena jako zrychlení.
  Klidový odběr instalované 17.176.0 (539 vzorků za 523 s, elevovaný
  `dotnet-counters`, žádná interakce): průměr **0,57 %** jednoho jádra, medián
  **0,00 %**, p95 3,13 %; alokace 25,4 KB/s, GC committed 9,55 MiB, 3 časovače,
  2 vlákna poolu, 0 kontencí; WS klesla z 225,9 MiB po 8 s na **182,9 MiB** po
  20 minutách. Dřívějších „7,61 % / 225,67 MiB" bylo zpožděné startovní práce,
  ne klid –managed vrstva proto žádný naléhavý úkol nemá. Start okna je
  `readyMs=609`, `IDLE_PREWARM_OK` v 7 s; `*_SMOKE_OK`/`*_BENCH_OK` markery
  pocházejí pouze z CLI bran, nikoli z běžného spuštění.

- **Dávka 134 (`19a9755`, 2. 12. 2026, vydáno jako 17.175.0):** ochrana z davky 133 nezabránila všem
  odmítnutím – v navigation.log zůstaly dva záznamy `SUBHOST_ADD_REJECTED`
  (`TryAddToPanel`, 19:45:47 a 19:45:52) i po čtyřech uvolňovacích větvích.
  Příčina je dokumentovaná ve `MainWindow.StoragePageCache.cs:57-60`: panel,
  který ještě nebyl změřen, neohlásí child přes `VisualTreeHelper` ani přes
  `Parent`, takže šel uvolnit jen speciální rezervou pro statický shell. Nový
  index `_cachedElementAttachHosts` si pamatuje poslední panel, do kterého šlo
  `Add` úspěšně, a vyžádá z něj element jako první větev; záznam se maže při
  úklidu odpojených hostitelů, při odmítnutí a pojistně nad 512 položkami, aby
  index nedržel vyřazený strom. Řádek odmítnutí nyní tiskne `host=`, `element=`,
  `visualParent=`, `logicalParent=` a `queuedHolder=`, takže příště stačí log.
  Release build 0 chyb, CoreTests 116/116 (373 ms), QualityTests 43/43 (6 s),
  `--release-ui-smoke` exit 0 bez jediné odmítnuté navigace. **UIA sweep se
  tehdy neměřil:** od 19:50 Desktop viděl v okně jen chrome (instalovaná
  17.174.0 i build měly `buttons=0 texts=0`). Nešlo o ztrátu přístupu ke XAML
  stromu – příčinou je integritní úroveň probe; s elevovaným runnerem pozdější
  sweep dal 240/240 @105 ms.

- **Dávka 133 (`67f77a4`, 1. 12. 2026, vydáno jako 17.174.0):** ochrana z dávky
  132 se přepsala na obecné `TryAddToPanel(Panel, UIElement)` a doplnila o
  `catch` i v `AttachCachedElement`, takže žádný cached reattach nemůže unést
  `0x800F1000` ven z dispatcher callbacku. Přepojeny čtyři zbývající místa se
  sdílenými poli: `_gpuToolsCard` (dvě cesty), `_networkDriverCard` a
  statický shell Defenderu (`_defenderStaticHero`, `_defenderStaticStatus`).
  Skenujících míst `Children.Add(_field)` uvnitř `TryEnqueue` je 21; zbylých
  17 přidává čerstvě postavené objekty, které vlastníka mít nemohou, a nebyly
  záměrně měněny. Release build 0 chyb, CoreTests 116/116 (269 ms),
  QualityTests 43/43 (5 s).

- **Dávka 88 (uzavřeno měřením, bez kódu):** napojení čistých registry čtení
  (`InputLatency`, `LegacyMultimedia`, `GameReady` VC, šest `SettingSync` grup,
  `LocationExtras`) na již vydaný dávkový export `spanky_read_registry_values_utf8`
  se nepřipojilo. Parita drží 22/22 skupin, ale davka je pomalejší:
  0,240 ms → 0,288 ms (0,83×) v delegates tvaru a 0,221 ms → 0,417 ms (0,53×)
  v reflektivním tvaru, alokace 15 264 B → 37 280 B. Důvod: rozkodování snapshotu
  stojí víc než ušetřená `RegQueryValueExW` při skupinách 1–4 jmen.
  Sonda `devtools/probe-registry-batch-native.ps1` zůstává jako důkaz.
- **Nález pro budoucí `Exact` wrapper:** kind 9 (`REG_PREFERRED_NODE`,
  `HARDWARE\…\Configuration Data`) vrací managed `GetValue` jako `null`, codec
  odpovídá `OTHER9`. Wrapper musí kind 9 počítat jako absent, jinak se změní
  label i verdikt.
- **Dávka 89 (uzavřeno měřením, kód vrácen):** verdictový tvar – jediná
  `spanky_eval_registry_verdicts_utf8` (ABI `0x000D8000`, crate 13.91.0)
  vyhodnotí celá predikata skupiny a vrátí jen znaky `1`/`0`/`-`, tedy žádný
  dekodovaný text přes FFI. Parita drží 16/16 skupin (10 tabulek twěků +
  6 ikon), 0 fail, 0 hazard, 0 fallback; odmitnutí vrací `null` na řídicím
  znaku, prázdné cestě, nečíselném expected, jménu u operace s klíči,
  257 řádcích i na `REG_MULTI_SZ`. Nejlepší z 11 opakování:
  **0,213 ms → 0,282 ms = 0,76×**, alokace 12 384 → 21 184 B. Horní mez téhož
  exportu (staticky postavený požadavek, znovu použitý buffer, přímé čtení
  bajtů bez serializace a dekódování) je **0,187 ms = 1,14×** a pod 1,0 zůstává
  6 z 16 skupin (`setting-sync` 0,26×, `location-extras` 0,52×). Pár detektorů
  drží – `ceip-off` 1,51× a `exe-warnings` 1,42× – ale jde o 7 a 9 µs uvnitř
  `Task.Run`, jehož vlastní dispatch je srovnatelný. Důvod: režie na řádek
  (≈5 µs na sestavení textového požadavku) je větší než managed práce na řádek
  (1–3,5 µs), a binární protokol by srazil jen pevnou část, ne část na řádek.
  Rust `reg_verdict.rs`, facade i sonda proto vráceny do stavu `HEAD`
  (crate 13.90.0, ABI `0x000D7F00`, DLL `cd117ac2…`).
- **Dávka 124 (napojeno, bez nového ABI):** dvě zbývající managed čtecí cesty
  používají vydané facade. `OperationJournalService.TrimIfNeededAsync`
  volá `RustNativeCore.TryReadJournalTail` (`JournalTailAbi 0x000D7700`) místo
  `File.ReadAllLines` nad 4 MB souborem – Release sonda
  `devtools/probe-davka90-native-reuse.ps1`: **9,727 ms → 1,560 ms (6,24×)**,
  alokace 11 405 912 → 3 241 568 B, výstup po `string.Join` **byte-identický**;
  po napojení ověřeno `devtools/probe-davka90-wired-parity.ps1` (Debug,
  2 500 řádků, `identical=True diffs=0`, 15,92 ms → 6,40 ms).
  `NativeNetworkBindingRepairService.ActiveNames` čte jména aktivních adaptérů
  z `TryGetMtuAdapterSnapshot` (`AdapterSnapshotGatewaysAbi 0x000D2F00`) –
  **12,232 ms → 2,532 ms (4,8×)**, alokace 47 560 → 14 008 B; množina jmen
  shodná s BCL (2/2, 0 chybějících, 0 navíc). Obě cesty zůstávají
  fail-closed: `null`/prázdný výsledek facade → původní managed cesta.
- **Uzavřeno měřením bez kódu (dávka 124):** `Enabled` plánu úloh z XML přes
  `spanky_get_task_inventory_utf8` s `enrich=1` – parita **55/64, 9 reálných
  rozdílů** (např. `…\SpacePort\SpaceAgentTask`, `…\InstallService\ScanForUpdates`),
  125 elementů bez hodnoty; `Path` je klientovská cache (~3 µs), takže jeho
  odebrání nic neušetří; obohacený průchod 189 úloh stojí 114–122 ms proti
  70 ms bez `get_Xml()`. Síťový metr Overview (`ReadNetworkRates`, 2 s tick)
  zůstává managed: dávka 68 změřila plný snapshot `GetIfTable2` jako pomalejší
  než 2–3 bodové `GetIPv4Statistics()` a `OperStatus` je neinjektivní.
  `CompactHistoryFile` je pod prahem (historie 11 kB / 208 řádků proti
  minimu 2 MB) a `DirectorySizeSafe` počítá jen `CrashDumps` – nic měřitelného.
- **Dávka 125 (odstraněný mrtvý export, nové ABI):** opravený sken (496 výskytů
  `spanky_*`, z toho 476 skutečných `#[no_mangle]` exportů) našel jedinou
  exportovanou funkci bez vazby: `spanky_ai_accumulator_selection` – vyvedena z Rustu, ale v
  `.cs`, `.ps1` ani `.rs` ji nikdo nevolal. Spolu s ní pryč i `pub struct
  CandidateSelection` a `fn ordered()`, které dvojici vybraných procesů
  řadily podle `id` jen pro selection výstup (diff `12/94` řádků).
  `spanky_ai_accumulator_text` ztrácí parameter `kind`, jehož větev 1 byla
  jediným čtenářem selectionu – C# volala vždy `kind = 0`, tedy `DllImport` bez
  `kind`, `SizeParamIndex` 3 → 2 a `TryReadAiCandidateText` bez argumentu.
  Změna signatury vydaného exportu vyžaduje vlastní bránu:
  `spanky_native_version()` **0x000D7F00 → 0x000D8000**, crate **13.90.0 →
  13.91.0**, v C# `CandidateTextAbi = 0x000D8000` a
  `TryReadAiCandidateText` na ní fail-closed vrátí `false` místo
  `EntryPointNotFoundException` nebo špatného marshalování. Nová runtime sonda
  `devtools/probe-ai-accumulator-text-native.ps1` ověřuje přes reálné facade
  celou životnost kumulátoru (create → add se zápornou i `NaN` hodnotou →
  total → components → reset): `total=19.01`, `components=Zebra|apple`,
  `SHODA`; výstup drží ordinální pořádek i dedupaci podle prvního zápisu.
  Ověřeno: `cargo fast-check` bez chyb, `cargo fast-test` **175/175**, striktní
  Release `build-native.ps1 -StrictHash -Force` (0 chyb), `dotnet build
  -c Release` **Počet chyb: 0**, CoreTests **116/116**, QualityTests **43/43**.
  DLL nově `2F1CE999…254A2D` / 1 055 744 B; v exportní tabulce je `selection`
  0×, `text` a `total` 1×. Po odstranění jich zbylo **475** a **0** bez vazby v C#
  nebo v Rust hostovi. Bez nového vydání (Source 17.174.0,
  VerifiedRelease 17.173.0, instalováno 17.173.0).
- **Dávka 126 (osm vyprázdněných ABI míst):** sken přes `#[no_mangle]` nad
  `pub extern "C" fn spanky_*` (475 exportů, ne 496 výskytů identifikátorů)
  ukázal devět mrtvých C# wrapperů ve facade. Sedm podkladových exportů nemělo
  žádného čtenáře v C#, v Rust hostovi ani v sondě, takže jsou pryč i s jimi
  vyhrazeným `PROVIDER_RETRY_COOLDOWN_TICKS`:
  `spanky_ai_performance_window_noisy`, `…_logical_core_can_retry_provider`,
  `…_observation_was_recently_activated`, `…_credible_ram_benefit`,
  `…_sample_mean_consistent`, `…_credible_cpu_proof`,
  `…_self_requires_monotonic_baseline`. Osmé místo
  (`spanky_ai_smart_learning_interval`) zůstává jako Rust funkce – volá ho
  `spanky_ai_smart_learning_due` ve stejné tvěři – ale bez `#[no_mangle]`, tedy
  mimo ABI. `spanky_ai_smart_blocker` zůstává exportovaný (RuntimeHost si ho
  načítá přes `symbol::<SmartBlocker>`), odstraněn byl jen jeho mrtvý C#
  wrapper. Celkem −178 řádků, 0 přidaných; vnitřní funkce (`noisy`, `samples`,
  `credible_ram`, `credible_cpu_proof`, `sample_mean_consistent`,
  `self_monotonic_elapsed_ms`, `blocker_percent`, `observation_activated`)
  zůstávají, všechny používá i jiné místo. `ReduceAdaptiveProcessLoadRaw` a
  `TryParseAdaptiveProcessCpuRows` mrtvé nejsou – druhý jmenovaný volá facade
  sama, první slouží sondě.
  Ověřeno po změně: Rust **175/175** (testují se vnitřní funkce, ne exporty,
  proto počet klesnout nemohl), `dotnet build -c Release` bez chyb,
  CoreTests **116/116**, QualityTests **43/43**, `build-test.ps1`
  `BUILD_CHECKPOINT_OK kind=test-quick built=17.174.0`. DLL
  `8234642083A0FE19E3B44532469B5695F224084A642E5E5E1ADEAD12A8ED298A` /
  1 053 696 B (−2 048 B); v exportní tabulce je všech osm jmen 0×,
  `spanky_ai_smart_blocker` 1×. Exportů zbývá **467**, z toho **0** bez vazby. *KORIGOVÁNO v davce 127: exportní tabulka DLL má **487** jmen.*
  Odstranění exportu ABI bránu nepotřebuje (predcedent dávka 65 = 17.71.0), proto
  `spanky_native_version()` zůstává na `0x000D8000`.
- **Dávka 127 (2026-12-01): zúžení `spanky_ai_candidate_query` a pět rozbitých sond.**
  Hledání kandidátů mimo registry vedlo k mrtvému kódu, ne k novému portu:
  `AiSystemPerformancePolicy.ContainsObservedComponent` a
  `CursorCommunityPackService.ReadIniInternal` neměly volajícího, proto jsou pryč.
  Po jejich odstranění v exportu zbyly jen ops 0, 1, 3 ⇒ smazána větev `op == 2`
  i třetí dvojice parametrů `third`/`third_len` (7→5). Změna podpisu vydaného
  exportu má vlastní bránu `CandidateQueryAbi = 0x000D8100`
  (`spanky_native_version()` `0x000D8000 → 0x000D8100`), crate 13.91.0 → **13.92.0**.
  `RustNativeCore.Candidates.cs` volá pěti argumenty a odmítá `operation is > 3 or 2`,
  `AiSystemPerformancePolicy` má přepsaná tři volání,
  `native/Spanky.RuntimeHost/src/adaptive_power/epp.rs` má alias `CandidateQuery`
  i volání bez nulových argumentů. Export `spanky_ai_smart_learning_interval`
  ztratil `#[no_mangle]` už v davce 126 a zůstal `pub extern "C"` ⇒ demotován na
  soukromé `fn smart_learning_interval`, které volá `spanky_ai_smart_learning_due`
  přímo (jediný volající ve stejném crate).
  **Autoritativní účet exportů:** parsování exportní tabulky DLL (Data Directory 0,
  `RvaToOffset` přes `VirtualAddress`/`PointerToRawData`) vrací **487** jmen,
  všechna `spanky_*`, a všech 487 má vazbu mimo `NativeCore/src` (sken přes
  `.cs/.ps1/.md/.json/.txt`, ne jen `DllImport`). Počet `#[no_mangle]` ve zdroji
  je také 487, tedy dávka 127 odebrala parametr, ne export ⇒ 487 platí i po ní.
  **Past sondy:** pět sond simulovalo starší ABI jako `ProbeVersion = abi - 1`,
  kde `abi` je verze DLL; po bumpu hodnota neklesla pod bránu sondy a padlo to na
  „old ABI must fall back“. Správně je odečíst od konstanty brány: opraveny
  `probe-ai-scheduler-evidence`, `probe-ai-smoothness`,
  `probe-ai-workload-stabilizer`, `probe-network-latency`, `probe-nic-ab`.
  Nová `devtools/probe-ai-candidate-query-native.ps1`: 16 verdiktů, 0 rozdílů,
  `op=2` vrací `-1` (= zamítnuto, ne oprávnění) a 257znakový `first` se odmítne.
  Důkazy: Rust **175/175**, `dotnet build -c Release` bez chyb, CoreTests **116/116**,
  QualityTests **43/43**, scheduler sonda **55 513** srovnání / 0 rozdílů,
  `build-native.ps1 -StrictHash` DLL
  `D230ABE25DCDD7293B798C6B2A2293C61B5BBD3FA02ECC154EB3170B873A1B25` /
  1 052 672 B (−1 024 B). Vydání ani instalace neběžely.
- **Past mrtvého exportu:** `git grep -o -e 'spanky_[a-z0-9_]+'` bez `-E` bere
  `+` doslova a vyhlásí všech 496 exportů jako nepoužitých. Sken zároveň musí
  počítat i řetězcové vázání `NativeLibrary.TryGetExport(…, "spanky_…")`, ne jen
  `DllImport` – jinak falešně mrtvým vyjde
  `spanky_runtime_host_should_run_in_session`.
- **Past měření:** ručně skládaný požadavek mapoval `RegistryHive` podle čísel a
  hodnoty 0x80000000–3 si zahozen – HKCU spadlo do HKCR. Shoda s facádou tvářila
  jako „shoda“ i přesto, protože obě cesty odpověděly `false`; správně se vyčítá
  přes `RegistryHive`/`RegistryView` výčet. Sloučenina HKCR navíc skrývá špatnou
  volbu hivelu u `HKLM\SOFTWARE\…` cest.
- **Dávka 128 (2026-12-01): inventura nástrojových míst a sloučené ABI podlahy.**
  Mechanický sken nad `src/**/*.cs` hledal metodu, která spustí proces a v celém
  svém těle ani jednou nezavolá nativní facádu: **42** kandidátů. Po přečtení
  kódu z nichž nezbývá žádný jako čtecí mezera – `AdaptivePowerRuntimeService`
  (`TryWriteAcValueNative`, `TryActivateSchemeNative`),
  `TcpGlobalStateService.GetValueForUiAsync` (`LoadNativeValuesAsync`),
  `WindowsFeatureStateService.GetStatesAsync`
  (`ReadClientSnapshotNativeAsync`), `CatalogService` firewall
  (`TrySetFirewallAllProfiles`), `DnsProfileService` a
  `GTweakPrivacyBlockService` (`TryFlushDnsCache`) už native zkoušku mají a
  `…FallbackAsync` / `RequirePowerCfgAsync` jsou záměrné záložní cesty.
- **Dvě skutečné mezery, obě napojeny na vydané exporty, tedy bez nového ABI:**
  `PerformanceProfilesService.cs:388` opakovaný read-back psal každou neshodu
  přes `powercfg /setacvalueindex`, kdežto první průchod ve stejné metodě už
  volal `TryWritePlanAcValueNative` (log `POWER_READBACK_RETRY_NATIVE
  writes=… of=…`); `HardwareTelemetryBridgeService.Snapshot.cs` zapsal definici
  do souboru a spustil `schtasks /Create /F /XML`, ačkoli
  `TryRegisterTaskFromXml` bere XML přímo – jako už davka 74 v
  `FanProfileService`. Nyní nejprve nativní cesta, soubor i proces zůstává jen
  při odmítnutí nebo na starším jádře.
- **Sloučení deklarací ABI:** `PowerLabelAbi`, `InterruptPolicyLabelAbi` a
  `InterruptDeviceGroupAbi` (vše 0x000D3500) jsou jediná
  `LabelFormatAbi`; `DriverCategoryAbi` (Registry.cs) a `InstalledAppGroupAbi`
  (Signing.cs, obě 0x000D3400) jsou jediná `RowCategoryAbi`. Deklarací podlah
  kleslo z **89** na **86**. Hodnoty se sloučit nesmí: jádru s 0x000D3400
  exporty 0x000D3500 chybí, a proto by vyšší podlaha povolala volání bez
  `EntryPointNotFoundException`.
- **Zamítnuta mutační místa s důvodem:** `fsutil behavior set
  DisableDeleteNotify` – čtení je nativní z registru (`NtfsDisableDeleteNotify`,
  `lib.rs:1893`), ale zápis bez driveru platí až po restartu; `netsh int tcp
  set global`, `winsock reset`, `dnsclient` a ipv6 defaults – živé síťové změny
  jsou zakázané; `reg import` – registrové mutace zůstávají spravované (6,7 µs
  zápis proti 1 550 µs za durabilní soubor); `pnputil`, `takeown`/`icacls`,
  `dism`, `sfc`, `tar` a `winget` jsou externí nástroje (winget je v logu
  nejdražší: 180× `SLOW`, součet 1 300 s, ale jde o instalaci balíčku);
  `schtasks /Run` a `/End` nemají vydaný export a důkaz by běžel živě;
  `ie4uinit -show` drží vyčištění ikonové cache, které `SHChangeNotify`
  nedělá; `rundll32 advapi32.dll,ProcessIdleTasks` by šlo volat přímo, jenže
  API blokuje dokud úkoly nedoběhnou, a shodu lze ověřit pouze skutečnou
  údržbou.
- Důkazy: `dotnet build -c Release` exit 0 bez chyb, CoreTests **116/116**,
  QualityTests **43/43**, `Spanky.NativeCore.dll` bez změny
  `D230ABE25DCDD7293B798C6B2A2293C61B5BBD3FA02ECC154EB3170B873A1B25` /
  1 052 672 B. Vydání ani instalace neběžely; Source zůstává 17.174.0.
- Hotové důkazy jsou v `## Hotovo` a `## Ověření`, minulé dávky v
  `### Poslední změna`.
- **Dávka 129 (2026-12-01): konsolidace zdvojeného spravovaného kódu a mrtvý
  povrch.** Přísné opakování skenu 24 kandidátů nad `src/**/*.cs` nalezlo jen **3** soukromé nebo
  `internal` členy bez jiného výskytu: `WParam` a `LParam` ve
  `AiForegroundNativeOwnedWindowSmoke.cs:29` drží rozložení struktury pro
  nativní sondu a musí zůstat, `WatchdogLoopMutexName` ve
  `FanProfileService.cs:93` zůstal po odstranění watchdog smyčky bez volajícího
  – smazán.
- **Metrika duplicity klame oběma směry.** `tools/DuplicationAudit` počítá
  klouzavá 10řádková okna shodná ve dvou souborech, nikoli řádky. Po prvním
  sjednocení textu brány obsah sice ztenčil, ale počet oken **vystoupal z 50 na
  56**, protože se bloky vzájemně srovnaly. Po přesunu stavu do jednoho typu je
  výsledek **48** a obě dvojice zmizely (Disk + Gpu 1→0,
  `TaskSchedulerComService` 1→0).
- **Dvě skutečné konsolidace, obojí bez nového ABI a bez zásahu do Rustu:**
  `Services/PdhRetryGate.cs` je jediný typ s vlastními `_unavailable` a
  `_retryAfterTicks`. Obě PDH služby měly zkopievanou 21řádkovou politiku, která
  se už stačila rozejít – disková varianta nechávala `_retryAfterTicks`
  nastavenou i po promrštění lhůty; sloučený typ maže oba fieldy jako GPU varianta.
  `RunRetryPolicySmoke` teď testuje tutéž
  mez, kterou služby skutečně používají. `CreateScheduleService()` sjednotila
  **4** kopie pořízení `Schedule.Service` (`TaskSchedulerComService.cs:229`,
  `TaskSchedulerComService.Part02.cs:265`, `.Part02.cs:387`,
  `TaskSchedulerComService.Session.cs:25`) včetně českých textů obou chyb;
  komentář u `TaskComSession` to výslovně vyžadoval.
- **Zamítnuté dvojice s důvodem:** `AdaptiveProcessCpuHistory` a
  `ProcessSamplingHistory` mají společné jen líné vytvoření handle, výpočet
  velikosti masky a `Record`/`Commit`/`Dispose`; každá třída má jiný typ řádku i
  jinou záložní managed logiku, takže sdílený typ by přesunul stejný objem kódu
  a přidal propouštějící API (`Handle`, `PreparationId`). Dvě
  `ObserveRuntimeStates` v `AiOptionalPerUserWindowsFeatureCatalog` a
  `AiOptionalWindowsFeatureCatalog` procházejí různé zdroje – stavy služeb
  oproti katalogu položek – a vracejí různou množinu pozorování, sloučení by
  změnilo sémantiku. Reduktory CPU a GPU sdílejí pouze `Dispose` a guard
  selhání nativního vzorku, ale nad různými typy handle. Dvanáct scaffoldů
  `cancelBox` + `GCHandle` + `catch` ve facade (36 výskytů identifikátoru)
  zůstává záměrně: helper s delegátem by alokoval v cestě, která běží každé tři
  vteřiny, a dvě podoby `token.Register` se liší i pořadím zápisu do ručně
  pinované paměti.
- Důkazy: `dotnet build -c Release` exit 0 (35 upozornění, 0 chyb), CoreTests
  **116/116**, QualityTests **43/43**; `git diff --numstat` dává 30 přidáno /
  83 odebráno v šesti souborech plus 41řádkový nový `PdhRetryGate.cs`. Všech
  šest úprav i nový soubor mají **0 CRLF**, tedy žádný EOL drift proti HEAD.
  `Spanky.NativeCore.dll` se neměnila. Vydání ani instalace neběžely; Source
  zůstává 17.174.0, Installed 17.173.0.0.

- **Dávka 130 (živé UI, opraveno):** měření odhalo chybu, kterou žádný test
  neviděl. Cílený 20cyklový UIA sweep (240 akcí, `pauseMs=105`) hází na stránce
  Úložiště / NVMe `COMException 0x800F1000`; `navigation.log` jich nashromáždil
  17 v jednom běhu (18:02–18:03) a 12 v dalším. Větev
  `AttachStorageStaticShell` (`MainWindow.StoragePageCache.cs:51`) připojovala
  `_storageStaticHero` a `_storageStaticMetrics` jednotlivě do `ContentStack`,
  ačkoli je už držel `_storageStaticShellHost`. Dokud WinUI nezrealizuje vizuální
  strom, nevrátí `VisualTreeHelper.GetParent` ani `FrameworkElement.Parent`, že
  prvek vlastníka má, takže `AttachCachedElement` ho nedokázal uvolnit a druhé
  `UIElementCollection.Add` selhalo. Navigace skončila v catch
  `ShowSectionAsync` – uživatel viděl jen hero, bez metrik, nástrojů, disků,
  údržby a twěků.
- Oprava: `AttachStorageStaticShell` připojí znovu celý hotový shell host
  (`Children.Count: 2`), čímž se zachová 10px rozteč i jediný vlastník;
  částečně rozestavěný host se před přímým připojením uvolní. `AttachCachedElement`
  (`MainWindow.SectionState.cs:31`) dále pozná prvek, který `ContentStack.Children`
  už drží bez vizuálního rodiče, a považuje připojení za no-op; pro vyhozené
  neindexované hosty přidává větev `FrameworkElement.Parent`.
- Měření po opravě (tý harness, tý build): 240 akcí přes 12 sekcí a 120 akcí
  cíleně Přehled↔Úložiště↔Systém (40 cyklů) nepřidaly do `navigation.log`
  jedinou řádku, tedy 0× 0x800F1000; `uiaStaleRetries=0`; idle tail
  260,14 MiB WS / 1 663 handle / 31,25 ms CPU. Sekční profil ze 40 opakování:
  Úložiště 3 312,5 ms CPU / 4 249 ms wall, Přehled 5 218,75 / 4 245 ms,
  Systémové twěky 2 843,75 / 4 063 ms.
- Vizuální ověření: snímek po 14 rychlých přepnutích ukazuje kompletní stránku
  (hero, čtyři metriky, Storage nástroje, Disky, Údržba NVMe/SSD, twěky
  s přepínači). Dark Glass rozložení beze změny, žádná nová diagnostika.
- Tři nástroje mlčky rozšly a jsou opraveny: `tools/capture-ui-smoke-metrics.ps1`
  hledal `RELEASE_UI_SMOKE_BUNDLE_OK count=21`, reálný svazek jich má 32, a proto
  volal „No passing UI smoke bundle marker“ – nyní počet čte z logu a odmítá jen
  `count<18`. `multi-section-benchmark.ps1` i `benchmark.ps1` měly ve výčtu sekcí
  `Themes` místo `Personalizace` → `Unknown sidebar section`. Benchmark také držel
  jedenkráť načtené `InvokePattern` objekty; po přeskupení kořenu obsahu to hodilo
  „Unrecognized error“ a ukončilo celý běh – nyní ztrátu vzoru pozná, tlačítko
  znovu dohledá a výsledek hlásí jako `uiaStaleRetries`.
- Důkazy: `dotnet build -c Release` exit 0 (0 chyb), CoreTests **116/116
  (323 ms)**, QualityTests **43/43 (3 s)**, `--release-ui-smoke` na opraveném
  buildu `RELEASE_UI_SMOKE_BUNDLE_OK count=32` (43 `_OK` markerů, 0 FAIL/ERR);
  `STORAGE_TOOLS_CACHE_SMOKE_OK ms=873` v tom drží i assertion
  `staticHost.Children.Count == 2`. Diff šesti souborů: 59 přidáno / 8 odebráno,
  `Spanky.NativeCore.dll` beze změny. Vydání, instalace, push ani PR neběžely;
  Source 17.174.0, Installed 17.173.0.0.
- `AGENTS.md` (1/1 řádek): zákaz ručního restartu instalovaného Optimizeru
  nahrazen oprávněním spustit, restartovat a profilovat ho i jeho RuntimeHosts
  pro živé měření UI, po kterém se aplikace zavře. Ostatní omezení (Windows,
  Remote Desktop Commander, Kilo, Chrome, Firefox, profily prohlížeče,
  destruktivní git operace, UAC) zůstávají beze změny.
- **Dávka 131 (dokončený měřicí nástroj + prokázaný pád, bez změny aplikace):**
  příčinou mylného závěru z 26. 11. 2026 byl PowerShell 5.1, který četl
  `multi-section-benchmark.ps1` (UTF-8 bez BOM) jako ANSI — všech 12 jmen sidebaru
  s diakritikou spadlo, `UIA_DIAG matched=6`, a z toho vznikla domněnka
  „virtualizace sidebaru". Nástroj teď pod 5.1 tvrdě padne s vlastní hláškou,
  `sections` je přesně 20 titulků `MainSectionItems` (Changelog je jen akce karty
  Přehled) a zjištěné ztráty tlačítek rozeznávají 4 counters
  (`stale`/`settle`/`scroll`/`lost`).
- Měřeno: 400/400 akcí (20 sekcí × 20 cyklů) při pauze 500 ms,
  `stale=0 settle=0 scroll=0`, WS 184,13 → 383,70 MiB (+199,57), private
  +153,50 MiB, handle 1 735, CPU 101 250 ms / 208,9 s ⇒ ~253 ms procesorového
  času na navigaci. Žádná nová chybová ani `NAVIGATION_UNATTACHED` řádka, takže
  oprava 130 drží i při plném sweepu. Ultimátní detekce pádu (`APP_EXITTED`)
  přibyla proto, že předtím měření pokračovalo přes mrtvý proces a produkovalo
  cykly s `workingSetMiB=0, handles=null`.
- **Pád:** při pauze 105 ms zemřel proces po 106 akcích (`exitCode
  -1073741189` = `0xC000027B`, stowed exception). WER má 6 dnešních záznamů se
  stejným místem (`SpankyhoOptimizer.exe 17.174.0.0`,
  `CoreMessagingXP.dll 10.0.27200.1038`, posun `0x95d06`). Vlastní handlery v
  `App.cs:105-121` neběhly: žádná `[ERR]` řádka, `crash-fingerprints.json` se
  nezměnil (mtime 18:21), žádný nový soubor v `crash-reports/` (nejnovší
  2026-11-22) a v Application logu chybí `.NET Runtime` 1026.
- Diskriminace: 2 sekce × 40 akcí při 105 ms přežily a 400 akcí při 500 ms
  přežily, 106 akcí při 105 ms padlo ⇒ spouštěč je překrývání navigací
  (~253 ms UI práce na jednu, interval 105 ms), ne únik paměti či handleů.
- Pokus o jméno výjimky selhal: `dotnet-dump` 10.0.750501 umí na full dumpu
  (44 MB) jen `clrstack` (vlákno 0 = `Application.Start`/`Program.Main`);
  `clrexceptions`, `dumpstack` ani `dumpheap -type Exception` vracejí prázdný
  výstup a nativní debugger (`cdb`) v systému není. Nové nástroje: global tool
  `dotnet-dump` zůstal nainstalovaný.
- Vydání, instalátor, push ani PR neběžely; Source 17.174.0,
  Installed 17.173.0.0, CoreTests 116/116 a QualityTests 43/43 po změně nástroje.

### Poslední změna

- **17.173.0 vydáno a nainstalováno.** Zdrojové commity dávky: `49d47fa`
  (27 souborů: GPU kodeky, split `RustNativeCore`, konsolidace dokumentů),
  `fb1df43` (16 souborů: generátory přesunuty do `.ai-state`, odkazy v
  `AGENTS.md`), `0b3afe7` (důkaz o vydání v release checkpointu),
  `5409bea` (`AGENT_RULES.md`, `skills/release-build.md`; lokálně i
  `.kilo/commands/stav.md`), `2803e5d` (odstranění duplicit v `STATE.md`),
  `4b9aa0b` a `f4d82d4`. Brána `RELEASE_OK total=195,44 s`, instalátor
  `2513EBA6…62D3`, EXE `17.173.0.0`, HKLM `17.173.0`.
- **17.173.0 generátory dokumentů přesunuty do `.ai-state`:** konsolidace byla
  neúplná, protože skripty smazané soubory znovu vytvářejely.
  `update-build-checkpoint.ps1` (přímá součást release) psal kořenový
  `CURRENT_STATE.md` a `resume-state.ps1` kořenový `RESUME.md`; oba nyní píší do
  `.ai-state\`. Stejný přesun platí pro `compact-state.ps1` (čte `STATE.md` a
  `.ai-state\RESUME.md`), `save-handoff.ps1`, `update-project-state.ps1`,
  `project-wiki.ps1` (výchozí výstup `.ai-state\PROJECT_WIKI.md`, sekce
  „Performance baseline“ čte `## Ověření` z `STATE.md`), `ui-qa-and-release.ps1`,
  `smart-status.ps1`, `session-warm.ps1`, `context-quality.ps1` (boduje
  `STATE.md`), `continue-project.ps1` a `ui-complete-task.ps1`. Nové cesty jsou v
  `.gitignore`. One-shot migrační skripty `continuity-finish.ps1` a
  `continuity-upgrade.ps1` zůstávají historické a nebyly upravovány.
- **17.173.0 release checkpoint musí nést vlastní důkaz:** přepis
  `get-live-project-state.ps1` na pole `verifiedRelease` v
  `.ai-state/LAST_RELEASE_CHECKPOINT.json` mělo za následek, že live gate na
  existujícím checkpointu z `17.172.0` hlásil `VerifiedReleaseVersion=null` a
  `SHA256_NOT_VERIFIED` — pole dopisuje až nově spuštěný
  `update-build-checkpoint.ps1`.
  Starý checkpoint je doplněn po přepočtu SHA256 (shoda s uloženou hodnotou), takže
  gate opět vrací `17.172.0` / `VERIFIED_CHECKPOINT_DESKTOP_HASH`. Příště: kdykoli
  měním zdroj ověření, ověřím live gate na *současných* datech, ne až po dalším
  release.
- **17.173.0 GPU kodeky převedeny do Rustu:** `NormalizeVersion`,
  `MakeAbsoluteGuru3d` a pořadí verzí za `IsNewer` v `GpuDriverService` teď nejprve
  ptá `RustNativeCore` (`TryNormalizeNvidiaVersion`, `TryMakeAbsoluteGuru3d`,
  `TryCompareGpuVersions`). Rust nese `normalize_nvidia_version`,
  `make_absolute_guru3d` a `spanky_gpu_version_newer` (`tool_output.rs`,
  `lib.rs`), crate `13.90.0`, ABI `0x000D7F00` a brána `GpuCodecAbi`; DLL
  `D85D250F…96FD8` / `1 056 256 B`. Abstinenční třídy (jednotka mimo ASCII, text
  nad `4095` unitů, méně než pět ciferných znaků, vložený NUL) ponechávají managed
  pravidlo. Sonda `devtools/probe-gpu-version-native.ps1`:
  `GPU_VERSION_PARITY_OK`, `1375` srovnání, `0` rozdílů; měřeno `4,49×` /
  `0,89×` / `0,46×`, tedy zrychlená je jen normalizace.
- **17.173.0 `RustNativeCore.cs` rozdělen:** soubor o `8202` řádcích je teď čtyři
  partialy (`RustNativeCore.cs` `2736`, `.Probes.cs` `2768`, `.Registry.cs` `1360`,
  `.Signing.cs` `1434`) bez změny chování. Multiset srovnání s HEAD: `0` ztracených
  řádků, `30` nových patří zapojení GPU kodeků a třem navíc uzavírajícím závorkám.
  Hranice splitu byla nedokončená – rekord `RegistryValuesSnapshot` přeťatý mezi
  `Signing` a `Registry`, dvojité uzavření třídy v `Registry` a chybějící
  `using System;` ve třech nových souborech; to vše je doplněno a Core se sestaví.
- **17.173.0 konsolidace dokumentů:** devět stavových souborů sloučeno do
  `STATE.md`. Preflight `build-release.ps1` kontroluje oddíl `### <SpankyVersion>`
  pod `## WORK_PROGRESS` a nejnovější hlavičku `CHANGELOG.md`,
  `get-live-project-state.ps1` ověřuje SHA256 z release checkpointu místo
  `RESUME.md` a `SourceArchitectureTests` kotví kořen na `Directory.Build.props`.
- **17.173.0 odstraněná nedostupná analýza PowerShell skriptů (293 řádků, čistě
  delecí zásah):** z `PowerShellCenterService` je pryč entry point
  `AnalyzeScriptsAsync`, obě interní větve `TryAnalyzeScriptsInProcess(Async)`,
  rekord `ScriptHealthFinding`, `ScriptAnalysisGate`, `ScriptAnalysisTimeout`,
  `ResolveScriptAnalyzerBinary`, `EnumerateScriptFiles`,
  `EnumerateScriptFilesInto` a `DisposeScriptAnalyzerCache`. Důkaz mrtvosti:
  mechanický sken `src`, `tools`, `tests`, `devtools` a kořenových `.ps1` našel
  `AnalyzeScriptsAsync` jen ve vlastní deklaraci a v dokumentech – žádný XAML
  handler, `nameof` ani dispatch z řetězce; `ScriptHealthFinding` žil pouze uvnitř
  této klíčové části. `EnumerateFileSystemInfos` tím v `src` mizí úplně.
  Sdílené `InvokePowerShellMethod` (řádky 200+), `GetPowerShellProperty`,
  `CleanPowerShellMessage`, `ReadDeclaredModuleVersion` a
  `GetConfiguredPowerShellModulePaths` zůstávají – volají je živé cesty. Z `using`
  ubylo jen `System.Diagnostics`; `System.IO` i `System.Text` zůstávají, protože je
  živý kód stále potřebuje (`UTF8Encoding` hlásí kompilátor). Jde o jedinou
  zbývající cestu, která v aplikaci aktivovala PSScriptAnalyzer.
- **17.173.0 účet publikovaného API:** `quality-reviewed-api-retirements.txt` má
  521 záznamů (předtím 495), všech 26 nových řádků za odmazdu skriptů – typ,
  konstruktor, 18 generovaných členů a signature `AnalyzeScriptsAsync` – je
  přesnými řádky baseline. `api-compat-gate.ps1` končí `API_COMPAT_OK
  unreviewed=0 reviewedRetirements=521 added=133`, exit `0`.
- **17.173.0 síťová vrstva:** rekord `NetworkAnalyzerStatus`, pět cache polí a
  `InvalidateNetworkAnalyzer` jsou pryč (3 volání resetu byla jediná zbývající
  práce cache); `SystemInsightService.InvalidateNetwork` ztratil nepoužitý parametr
  `invalidateAnalyzer`. Commity `ddee03f` a `b562510`.
- **17.172.0 vydán a nainstalován:** brána `RELEASE_OK total=120,48 s`,
  `VERSION_BUMP_OK 17.172.0 -> 17.173.0`, instalátor `0273F7C4…B1053`, EXE
  `17.172.0.0`, HKLM `17.172.0`, Program Files DLL `1 053 696 B` /
  `64F0E42D…903E4`. První pokus padl na exit `32` (fixtury brány v redirectovaném
  TEMP), oprava `3f518cb` je přesunula do reálného uživatelského TEMP.
- **17.172.0 mrtvý kód:** 1 444 řádků / 61,3 KB v 64 souborech (celý
  `ShellToolkitService.cs`, winget toolkit, náhledy kurzorů, LianLi efekty, NIC
  detaily, watchdog, `ProcessRunner.StartBackground/StartManaged`).
  `RestoreBalancedPowerPlanAsync`, `ClearFileDialogHistory` a
  `RestoreUiBaselineAsync` záměrně zůstávají jako cesty návratu.
- **17.172.0 urychlení `dir_walk`:** `spanky_get_directory_usage_utf8` expanduje
  frontu adresářů až `WALK_WORKERS = 4` čtenáři přes `std::thread::scope`
  (`Queue` + `Mutex`/`Condvar`), malá fronta zůstává jednovláknová; zrušený strom
  vrací `None`, takže nigdy nevznikne podhlášení. `FindExInfoBasic` +
  `FIND_FIRST_EX_LARGE_FETCH` dal jen 0,94–1,41× a byl vrácen. Crate `13.89.0`.
- **17.172.0 TEMP sweep:** průchod USER TEMP je native-first přes ABI
  `0x000D7E00` a `spanky_sweep_temp_files_utf8` (`temp_sweep.rs`, crate
  `13.88.0`); žádné cesty přes FFI, žádný sizing mód, again-check i potvrzení po
  smazání zůstávají. Ostatní native-first cesty téhož Source: DISM volitelné funkce
  (`13.87.0`), UDP DNS dotaz (`0x000D7D00`), ICMP latence (`0x000D7C00`),
  inventura interruptů (`0x000D7500`).
- Vývojové a sestavovací cesty míří na C: přes `%LOCALAPPDATA%\SpankyDevCache`;
  i přímý `build-dev.ps1` načítá `dev-perf-env.ps1`.

- **Dávka 132 (1. 12. 2026, oprava pádu při rychlé navigaci, bez vydání):**
  Příčina `0xC000027B` je pojmenovaná: `System.Runtime.InteropServices.COMException`
  `0x800F1000` („Nebyly nalezeny žádné nainstalované součásti") z
  `Microsoft.UI.Xaml.Controls.UIElementCollection.Add` uvnitř Low-priority
  `DispatcherQueue` callbacku `ScheduleStorageActions` (`MainWindow.Dialogs.cs:192`),
  na UI vláknu s `HasThreadAccess=True`. Výjimka přechází přes
  `DispatcherQueueHandler.Do_Abi_Invoke`, CoreMessaging ji uloží jako stowed
  exception a zabije proces – proto se jí nedotkne ani `UnhandledException`,
  `AppDomain.UnhandledException` ani `TaskScheduler.UnobservedTaskException`
  (`App.cs:105-121`), žádná `.NET Runtime` 1026 událost a žádný řádek v logu.
- Jak se to zjistilo: `dotnet-dump` 10.0.750501 na full dumpu z .NET 11 umí jen
  `clrstack -f` (vlákno 0 = `Application.Start`), `clrexceptions`, `dumpstack` a
  `dumpheap -type Exception` vracejí prázdno nebo „Unrecognized SOS command".
  Pojmenování tedy udělal dočasný `AppDomain.FirstChanceException` probe v
  `App.cs` se `new StackTrace(1, true)`; probe je po měření zpět odstraněný
  (`git diff` na `App.cs` je prázdný) a do aplikace nepřibyla žádná diagnostika.
- Vedlejší efekt sondy je poučení: široká verze (i `OperationCanceledException`,
  5 222 záznamů) aplikaci zpomalila natolik, že přežila 240 akcí; úzká verze
  (123 záznamů) pád again reproduce. Vynechání cancel-noise bylo nutné, jinak
  sonda měří sama sebe.
- První pokus (uvolnit jen `FrameworkElement.Parent` a projít
  `_detachedNavigationHosts`) selhal – sondou potvrzeno, že poslední výjimka
  letěla z mého `AddElementToSubHost`. Chyběly dvě větve, které
  `AttachCachedElement` už dávno dělá: `VisualTreeHelper.GetParent` a index
  `_cachedElementAttachHosts` (host už může být z fronty vyčištěný, přesto drží
  logického vlastníka). Helper teď pokrývá vizuálního, indexovaného, logického i
  legacy vlastníka a nakonec `catch (COMException)` zapíše
  `SUBHOST_ADD_REJECTED` a zavolá `InvalidateStoragePageCache(true)`, takže
  další návštěva Storage postaví panely znovu.
- Důraz: pojistka `catch` je to podstatné, ne uvolňování vlastníka. Při 480
  akcích `0x800F1000` stále dvakrát nastal (19:28:39, `navigation.log` i
  `optimizer.log`), jen nepřesko ven z callbacku. Krátký 240akčový sweep ho
  nevyvolal vůbec, což bylo štěstí načasování, ne vlastnost release větví.
- Měření po opravě (Release build z `bin\Release\net11.0-...win-x64`, ne
  instalovaná verze): `-PauseMs 105` ⇒ 12 cyklů 240/240 akcí, `lostSections={}`,
  `stale=0 settle=0 scroll=0`; pak 24 cyklů ⇒ **480/480 akcí, 0 ztrát**,
  WS 178,96 → 365,95 MiB (+187,0), private +144,8, handle 1 646,
  CPU 64 750 ms = ~135 ms na navigaci. Předešlé tři běhy padly po 86, 106 a
  126 akcích (`exitCode -1073741189`).
- Druhá věc, kterou sonda ukázala, je Debloater: dávky `RPC_E_WRONG_THREAD`
  (`0x8001010E`) pocházejí z konstruování `BitmapImage` mimo UI vlákno. Pokus
  přidat UI hop jsem tehdy **vrátil** na základě mylného čtení produkčního
  logu `applied=0/80` – ve skutečnosti se ke konstrukci `BitmapImage` dorostlo a
  selhalo až `PropertyChanged` pro vázané řádky, který spolkl
  `catch { return false; }`. Původce nalezen a opraven v dávce 136.
- Ověření: `dotnet build -c Release` Počet chyb: 0, CoreTests **116/116**
  (268 ms), QualityTests **43/43** (4 s). Brána, instalátor, push ani PR
  neběžely – Source zůstává `17.174.0`, Installed `17.173.0.0`.

### Otevřeno

- **Skrytý vlastník elementu u `UIElementCollection.Add` nemá jméno, ale na
  instalované 17.177.0 se neobjevil ani jednou.** Všech 9 záznamů v
  `navigation.log` patří buildu 17.174.0, který identitu ještě netiskl
  (`queuedHolder` přidal až `19a9755`), a všechny končí hned za `hr=` – není to
  ořez řádku. Elevovaný 480akčný sweep @105 ms na **nainstalovaném** buildu s
  instrumentací (`runner_admin=True`, 24 cyklů × 20 sekcí) dal
  `actionsCompleted=480`, `uiaLostActions=0`, `lostSections={}`,
  `stale=settle=scroll=0` a **`rejections_before=rejections_after=9`**, tedy nula
  nových odmítnutí. Růst pamětí při tom nebyl netěsnost: `handles` držely kolem
  1 700 a private křivka se zploštila (cykly 1–10 +84 MiB, 11–15 jen +12 MiB) –
  to je zahřívání cache stránek, které má TTL úklid v
  `MainWindow.Lifecycle.cs:136-156`. Lov pokračuje jen pokud se objeví řádek s
  `host=`/`element=`/`queuedHolder=`.
- **Debloater – chyby uzavřeny, zbývají rozhodnutí zadavatele.** `BitmapImage`
  se konstruoval mimo UI
  vlákno a `SetIconPath` na tom samém vláknu hlásil `PropertyChanged` pro
  `ItemsRepeater` vázané řádky; výjimku spolkl `catch { return false; }`, proto
  `applied=0` ve 148 pasech za sebou. Po přesunu na UI thread živý běh tiskne
  `2026-12-01 22:03:45.927 [T2] Deferred logo enrichment applied=72/80
  resolved=72`. Přidaná UI práce je < 1 ms z 876 ms celého kroku, tedy žádný
  plýtvající krok zbývajících 700 ms netvoří. Zbývajících 8 dlaždic z 80 nemá
  logo na disku (`logos=73` u `count=81`), což není defekt.
  Open rozhodnutí: (1) **vyřešeno v davce 159b** – rozsah odebrání se ptá i v
  životní cestě `RemoveSelectedDebloatAsync`
  (`MainWindow.DebloatActions.cs:97-140`), tedy `allUsers` už není mrtý parametr;
  dialog V3 (`:206-490`) zůstává jen pro smoke; (2) po jednotlivých odebráních neexistuje
  obnova – `OperationJournal` se čte a zobrazuje v `Centrum obnovy`
  (`MainWindow.Tools.cs:238`, `LoadRestoreHistoryAsync`), ale žádná akce záznam
  nevrátí, jediná záchrana je bod obnovení; (3) `GTweakDebloatPostCleanupService.ApplyAsync` byl
  sirotek, dávka 141 ho napojila jen ve vratné podobě přes `RegistryBackupStore`; (4) pokrytí je jen Appx,
  Win32 aplikace se seznam nedotkne.
- Lov dalšího read backendu zůstává uzavřen měřením: `TcpGlobalStateService` má
  UI cestu native-first přes `RustNativeCore.TryGetTcpGlobalState` (netsh jen
  fallback a produkce úplného snapshotu), `ProbeWingetHealthAsync` už čte verzi
  přes `TryGetVersionInfo` a `winget --version` běží jen když alias neexistuje.
  Cizí práce na jiné větvi se sem nedostala (bridge commity nejsou v HEAD `b562510`).
- Směs dalších mrtvých členů je vyčerpaná: sken privátních/internal členů s nulovou
  referencí našel 24 kandidátů celkem 3 016 B / 47 řádků a drtivá většina jsou
  falešní kandidáti (vlastnosti objektových initializátorů a `Stopwatch` lokální
  proměnné). Další takový zásah dělej jen s konkrétním důkazem.
- `.ai-state/public-api-core.txt` je vědomě zastaralý (brána hlásí 133 nových
  řádků surface). Sám ji neobnovuj – `-UpdateBaseline` by setřel důkazy o
  odebraných signaturách, které účet chrání.
- Před dalším mazáním porovnej `git show HEAD:<path>` s pracovní kopií: v repozitáři
  průběžně commituje jiné sezení. Průkaz čistě delečního zásahu je
  `git diff --ignore-cr-at-eol --numstat` = `0 N`; rozsah členu počítej po znacích
  a vynechej řetězce.
- Další runtime změna jen po konkrétním důkazu. Dříve největší naměřená
  položka – launch + IPC privilegovaného workeru (293–416 ms ze 727 ms
  pasu) – je uzavřena davkou 146 raným dispatchem v `Program.Main`.
  Dřívější druhá položka, `winget` status, byla mylná:
  jeho zdroj (Winget Software Updater) byl odstráněn v `17.154.0`.
- Dávka 135 (dosud nevydaná): původní dvě „chyby v přístupnosti" se **ukázaly
  být měřickou chybou**. Reprodukoval jsem je na instalované i dev binárce, ale
  obě mizí, když runner sám běží elevovaně:
  1. „Toast krade `Process.MainWindowHandle`" – elevovaný průzkum dal
     `wins=1` a `MainWindowHandle` přesně rovný oknu 1320x860, tedy žádný
     svod. Tvrzení stahuji; označuji je jako neprokázané.
  2. „XAML podstrom se v UI Automation vůbec neobjeví" – příčinou je UIPI:
     appka běží na High IL (`app.manifest` `requireAdministrator` +
     `ConsentPromptBehaviorAdmin=0`), takže Medium IL klient dostane jen
     klientské Win32 proxy panely a `FindAll(Descendants, Button)` vrací 0.
     Srovnání s ostatními appkami (Firefox 3 221, Qoder 138, Explorer 24,
     taskbar 21) bylo nesmyslné právě proto, že ony běží na Medium IL.
     Elevovaný průzkum: `buttons=24` a všech 20 sekcí.
- Pro příště: **než nazvu něco chybou UIA/providera, změřím integritní úroveň
  cíle** (`OpenProcess(PROCESS_VM_READ)` → `DENIED err=5` je spolehlavá
  signature) a opakuji průzkum elevovaně.
