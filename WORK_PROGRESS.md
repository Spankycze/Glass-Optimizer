## 17.43.0 — 21. 11. 2026, Dávka 27 (dokončena, vydáno 17.42.0): velikost adresářového stromu v jedné enumeraci
- Sklenička čističe dala `Directory.EnumerateFiles` na adresář, pak na **každý** soubor
  `File.GetAttributes` (reparse test) a `new FileInfo(path).Length` — dva metadata round-tripy
  navíc, i když je atributy i 64bitová velikost už v záznamu `FindNextFileW`, a navíc materialezovala
  všechny cesty. Nový `src/dir_walk.rs` odpoví soubory, bajty, adresáře, přeskočené reparse, chyby a
  depth-limit v jednom průchodu zásobníkem; export `spanky_get_directory_usage_utf8(root, cancel,
  buffer, capacity)` vrací 6 buněk jako jeden UTF-8 řádek. `DirectorySize` bere native odpověď,
  `ClearVerifiedAsync` si nechává `EnumerateTreeNoReparse` — mazání potřebuje seznam cest.
- **A/B ve stejné Release konfiguraci, tutáž smoke:** `--catalog-audit-smoke` **40,22 s → 2,81 s**
  (gate) resp. **4,28 s** na nainstalované 17.42.0; `--cache-cleanup-smoke` 1,01 s. Celá full-test
  brána **121,68 s → 101,15 s**. Oracle `os.scandir` + `os.stat`: `%TEMP%` **145 479 souborů,
  24 486 adresářů, 22 249,7 MB, 34 reparse** = `parity=OK`, native pass 2 398,57 ms, drobné cache
  0,25–1,22 ms; `NULLROOT/RELATIVE/WILD/MISSING=-1`, `TINY=-21`, zrušení abort do ~51 ms.
- Kontrakty: `\\?\` prefix vypíná parsování cesty, proto se normalizuje předem (`/`→`\`, koncové
  separátory, odmítnutí wildcards, jen kořenovaná cesta). Kořen jako reparse = nuly, shodně s
  managed procházením. `depth_limited` i zrušení znamenají **žádný verdikt** (-1) → fallback,
  nikdy podhadnocení. Runtime ABI `0x000D2100`, `RuntimePolicyAbi` zůstává `0x000D1900`.
- Úklid: `artifacts/.cache` zbaven 168 jednorázových probe souborů a zastaralé kopie installeru
  (308 → 260 MB); ponechány build outputy (`app-publish`, `runtime-host-publish`), `.fp`/`.sha256`
  fingerprints watcheru a snapshot `foreign-refactor-snapshot-20261121`.
- **Brána:** `RELEASE_OK total=142,42s` (`GATE_OK`), installer SHA-256
  `5C4A5B4F391CCBCF8F33EA3F2FC92AF8187E645BEE548A6681D7D06F064AF2E5`, `INSTALL_EXIT=0`,
  `APP_VERSION=17.42.0.0`, HKLM `Glass Optimizer 17.42.0`, nainstalovaná native DLL
  `4D647F2A22F77B4DDEB50F42EC384423691F3272130508CB3402E12CFA135A09` = táž binárka proti níž běžel
  probe i gate. Dávky 21–27 **nainstalovány a zacommitovány** (`3bebc20`), předtím blokovaly
  `build-release.ps1` (verze zdrojů mladší než 17.42.0 bez commitu).

## 17.42.0 (vydáno 17.41.0) — Dávka 26: read-back schématu + registry služeb v Rustu
- `spanky_get_active_power_scheme_name_utf8` spojuje sizing i value read, trim a odmítnutí
  tab/newline do jednoho P/Invoke; `spanky_read_service_registry_utf8(service, fields, …)` otevře
  `Services\<name>` jednou a vrací 6 sloupců (`name`, `ImagePath`, `Type`, `Start`, `Enum\Count`,
  `Parameters\ServiceDll`) pro `ReadStartType`, `ReadDriverRegistrySnapshot`,
  `IsWindowsOwnedServiceEntry`, `ReadServiceStartType`.
- **Dva defekty chytil probe, ne kompilátor:** `unit <= 0x20` zamítl 235 legálních jmen s mezerou
  (`Steam Client Service`); `if`/`else` mezi `Enum` a `Parameters` nikdy nepřečetl `ServiceDll`
  (`mismatch=219`). Oracle proti `winreg`: **`PARITY checked=783 mismatch=0`**; A/B 220 služeb
  `7,09 ms` vs `9,26 ms`, v appce `powerMs=1` ve **32 ze 34** vzorků. Policy zůstává managed.
  Brána: `RELEASE_OK total=133,75s`, installer `7629D6B1…`, HKLM `Glass Optimizer 17.41.0`.

## Předchozí ověřené dávky
- 25 (17.40.0): `gpuMs` **114–168 ms** z `totalMs` 145–176 ms, protože `GetGpuNameFast()` bral první
  `Display` řádek z celé inventury (201 zařízení × ~12 syscallů). `spanky_get_device_inventory_utf8`
  filtruje už v `SetupDiGetClassDevsW` → produkce `gpuMs=7–9`; A/B plná **127,86–154,35 ms** proti
  `Display` **2,55–4,57 ms**. Nástrahy: neznámá třída **není chyba** (success, `required = 0`,
  nulový GUID) → guard; `null` string z C# nikdy není NULL pointer. `RELEASE_OK 151,32s`,
  ABI `0x000D1F00`.
- 24 (17.39.0): 24 míst + `ReadCimRows` na `TryReadUtf8Snapshot` (null-probe platil enumeraci
  dvakrát) → **223,41 → 109,07–116,65 ms**; SMBIOS/dependents vrací přesné `-required`;
  `scm_connect` cache v šumu → nevykazováno. Zamítnuto: bulk `net_adapter_cim`, `GetPresentDevices`.
  `RELEASE_OK 143,67s`, ABI `0x000D1E00`.
- 22 (17.37.0): `src/file_meta.rs` — jeden `CreateFileW` + `GetFileInformationByHandle` pro
  velikost, oba časy i file index (`FILEMETA_MISMATCH=0`, 11 vs 23 ms); `LogTail` s
  `Decoder(flush:false)` (4 580 → 303 B); `RELEASE_OK 130,72s`. 21 (17.36.0): `authenticode.rs`
  (`VERIFY_MISMATCH=0`, 4,43 vs 4,18 ms = rovnost, signer fragment záměrně managed).
  20 (17.35.0): `wmi_events.rs` — jedna procesová subskripce přes `#[implement(IWbemObjectSink)]`,
  `Indicate` jen počítá, přes hranu nejde `VARIANT`/`BSTR`/`IWbemClassObject`.
- 19 (17.34.0): Lian Li tachometr jako jedna native transakce, `nvml.rs` s cooldownem — parita
  1,01 vs 1,98 ms, `rpm_max_delta=0`. 18 (17.33.0): NIC properties TSV, 28/28 řádků `mismatch=0`.
  17 (17.32.0): odkazový řádek + `MediaConnectState`, 113 → 45 ms. 16 (17.31.0): Memory
  Compression, klíčové `CoSetProxyBlanket`. 15–13: `SystemRestore` + `Win32_OptionalFeature`,
  CIM adaptér, BIOS odstraněn. 1–12: `ai_*` moduly, `ai_gates.rs`, inventář disků bez admina,
  .NET 10→11 u 31 csproj.

## Otevřené
- **Kam dál v read-path:** dávka 27 ukázala, že se vyplatí hledat i mimo snapshot přehledu — sken
  disku ve čističi byl nejdražší čtenář v aplikaci. Katalog `ClearVerifiedAsync` zůstává managed
  záměrně, protože potřebuje seznam cest.
- **Záměrné managed fallbacky:** `user32` (okenská volání WinUI), `gdi32`, message pump, tray menu,
  HID feature report a process-wait jsou event-driven — Rust hop tam latenci přidává, ne ubírá.
  Po prověření zamítnuty bulk `net_adapter_cim` a přepis parse TSV.
- **Dávka C (mutace, až nakonec):** `CreateRestorePoint`, MMAgent Enable/Disable, binding
  enable/disable, `ApplyRegistryValues` put, pagefile `Win32_ComputerSystem` `Put` — jen s
  read-back a důkazem vratnosti; `advapi32` tokeny/služby patří sem.
- Debloater úplně nakonec; MTU setter bez důkazu persistence neměnit; `error MSB3030`
  (RuntimeHost copy) je prostředí. `--keyboard-activation-smoke` a `--section-tab-smoke`
  závisí na reálném foreground → při selhání ověřit `*-audit.ps1`.
- Ve `RustNativeCore.cs` zůstávají dva volané-nikoli `TryReadServiceRegistryCell` /
  `…Number` (původ z paralelní editace `AiSystemResourceManagerService`); ponechány, protože
  souběžná relace je znovu potřebuje. `src/SpankyOptimizer.Core/Contracts.cs` má po cizí editaci
  zastaralé dokumenty o RAM optimalizacích — **neupravovat**.
