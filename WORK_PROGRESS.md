## 17.44.0 — 21. 11. 2026, Dávka 29 (změřena a zamítnuta): tree read registry v Rustu
- Přidán `spanky_read_registry_children_utf8(hive, view, subkey, value_names, buffer, capacity)`
  (`reg_values::read_children_rows`): `RegEnumKeyExW` + per-child `RegQueryValueExW` pro jen
  požadovaná jména (list oddělený U+0001), řádky `child\tname\tkind\tdata`, sentinel kind `-1`
  pro „jméno neexistuje / child nelze otevřít“, ABI `0x000D2300`, managed
  `RustNativeCore.TryReadRegistryChildren` + dva voliče (`AppDetectionService.AddFromUninstall`,
  `ShellToolkitService.TryResolveClinkFromUninstall`).
- **Parita drží:** `checked=7 bad=0` proti `winreg` (288/332/82/864/0/3/2 řádků, text i kind
- žádné); neexistující rodič selhává zavřeno na obou stranách.
- **Port se nezavedl, protože C# A/B ve stejném buildu prohrál: managed 4,335 ms vs native
  9,374 ms (0,46x)** nad týmiž třemi hive/view (`...CurrentVersion\Uninstall`, 2 jména). Python
  oracle přitom ukázal 1,79x (7,618 vs 13,666 ms) — **winreg je výrazně pomalejší než
  `Microsoft.Win32.Registry`**, takže oracle v jiném jazyce tady nemůže rozhodnout.
  Důvod: managed udělá přesně to samé volání (open + N point lookups + close), snapshot navíc
  staví a parsová text a marshallová i jména, o která nikdo nežádá.
- Zdroje vráceny na `df0455a` (app DLL znovu `0D77070E…`, QualityTests **43/43**), experiment
  zachován v `artifacts/.cache/b29_rejected_tree_read.patch` pro případ, že by se hledal
  širší tvar (stovky jmen, malý počet childů).
- **Vedlejší objev:** `build-native.ps1 -Release` ze **stejných** zdrojů dal `DA01C1EB…` při
  téže velikosti 627 712 B proti commitnuté `0D77070E…` → build native není byte-reprodukovatelný.
  Shoda `sha256` dokazuje jen okopírování téhož artefaktu (build → app → installer → Program
  Files), nikoli shodu zdrojů.

## 17.44.0 — 21. 11. 2026, Dávka 28 (dokončena, vydáno 17.43.0, zacommitováno `df0455a`): registry hodnoty + version resource + TRIM v Rustu
- `StartupAndSystemServices.ReadKey` dával `OpenBaseKey`, `OpenSubKey`, výčet jmen a pak
  `GetValue` na **každé** jméno — dva openy a ~dvě registry volby na položku, i když
  `RegEnumValueW` vrací jméno, typ i data jedním voláním. Nový `src/reg_values.rs` s exportem
  `spanky_read_registry_key_values_utf8(hive, view, subkey, buffer, capacity)` odpoví celý klíč
  jako řádky `name\tkind\tdata` po jednom openu; `RustNativeCore.TryReadRegistryKeyValues` je
  parsá na doménové buňky a **jakákoli** nedekódovatelná řádka zahodí verdikt pro celý klíč.
- **A/B na hranici, týž proces, tutáž Release:** `NT CurrentVersion` (33 hodnot) **0,102 vs 0,332 ms**,
  `RecentDocs` (150) **0,470 vs 1,777 ms**, `Services\Winmgmt` **0,045 vs 0,113 ms**, devatenáct
  reálných klíčů **1,148 vs 3,047 ms (2,65x)**; klíč s jednou hodnotou na rovnosti (0,015 vs 0,017).
  V appce se neměří — `startup-render ms=2242` řídí okno, ne čtení, proto se claimuje jen hranice.
  Inventář před i po: `apps=28 system=54 total=82`, `renderMs=30`.
- **Verze executable jedním voláním:** `spanky_get_version_info_utf8(path, buffer, capacity)`
  (`src/ver_info.rs`, `version.dll`) nahrazuje `FileVersionInfo.GetVersionInfo` na třech místech
  (`PublisherOfExecutable`, `AdvancedCenterService` winget, `PowerShellCenterService`) a vrací
  `CompanyName`, `ProductVersion`, `FileVersion` s prioritou language-neutral překladu.
  **2,115 vs 3,771 ms (1,78x)**; parity dokázaná dvojím čtením téhož souboru v témž okamžiku.
  Sweep **6819** binárek: vždy právě jeden `\VarFileInfo\Translation` blok, takže pořadí bloků
  tyto tři klíče na tomhle stroji nemůže změnit.
- **Dva defekty chytil probe, ne kompilátor:** MULTI_SZ stíral reálný element —
  `PendingFileRenameOperations` ukládá *dvojice*, druhý člen je u mazání záměrně prázdný, a první
  kódování ho zahodilo (**33 proti 34**); `multi_parts` odebírá jen terminator seznamu. Hodnota v
  `HARDWARE` deklaruje `REG_DWORD`, ale enumeruje se jako 1 bajt (point lookup vrátí 4) → integer
  kind s `x`-hex buňkou teď **odmítne verdikt** místo nula-padded čísla. Buffer jména 512 unitů s
  růstem na `ERROR_MORE_DATA` místo zákonných 16 383 zvedl sweep z 1,95x na **2,65x**
  (`RegEnumValueW` hlásí přeplněné jméno i data týmž kódem, musí růst oba).
- **Zákeřný závod v aggregate procesů (blokoval bránu, exit=72):**
  `spanky_get_named_process_aggregate_utf8` změřilo velikost snapshotu a pak ho jednou naplnilo —
  procesy přibývají rychleji, než trvá enumerace, takže naplnění řeklo „potřebuju víc" a odpovědělo
  **žádný verdikt**; `BackgroundProcessSnapshotService.Capture` selhává zavřeno. Teď opakuje naplnění
  na požadovanou velikost (4×, strop 16 MB). Pod `cmd.exe` churning: **183 z 400 bez verdiktu před,
  1 z 400 po.** Klíče snapshotu jsou stony bez přípony (`explorer`, `svchost`) — přesně co
  `RelevantProcessNames` posílá.
- **TRIM se choval jako neměřitelný, i když měřit šel:** `NtfsDisableDeleteNotify` je **přepis**, ne
  nastavení — na tomhle stroji neexistuje vůbec (`Control\FileSystem` má 45 jmen, žádné
  `*DeleteNotify*`) a Microsoft dokumentuje NTFS trim jako defaultně zapnutý. Reader odpověděl
  „žádný verdikt", `ReadTrimState` spadl na 24h cache a po jejím stárnutí padl state-accuracy audit
  (`storage.trim`, **exit=51**). Absentní hodnota teď znamená **zapnuto** (neotevřený klíč, špatný
  typ nebo mimo rozsah dál bez verdiktu; přítomná hodnota vždy vyhrává). Oracle:
  `fsutil behavior query DisableDeleteNotify` = `NTFS = 0 (Allows TRIM …)`, export odpoví `enabled=1`.
- Parita: **`ROWS checked=16 ok=16`** proti `winreg` včetně obou WOW64 viewů; sweep druhů
  `SZ/EXPAND/REG_NONE/DWORD/MULTI/QWORD` = 66/9/158/65/7/1 hodnot, 8 z 9 klíčů přesně. Buňky sdílejí
  gramatiku (`-`, `~`, `^^ ^I ^J ^M ^Z`, `x`-hex). Runtime ABI `0x000D2200`, `RuntimePolicyAbi`
  zůstává `0x000D1900`; oba importy jsou additivní. Nic se nepíše: žádná hodnota, služba, driver ani
  power setting; žádné nové UI, žádná diagnostika, žádný testovací soubor.
- **Brána:** `RELEASE_OK total=107,44s`, full-test `BUILD_CHECKPOINT_OK kind=test-full built=17.43.0`
  (91,29 s), CoreTests **116/116**, QualityTests **43/43**. Installer SHA-256
  `11AD5F387A22FED9AE1080EEC0D1044E979F747A3B588B295EB6342587F34C43`, `INSTALL_EXIT=0`,
  `APP_VERSION=17.43.0.0`, HKLM `Glass Optimizer 17.43.0`, nainstalovaná native DLL
  `0D77070E7B1C4E8CC73C50F784574683AFF9E1441AD5C6CD3C26A792911FFA50` = táž binárka proti níž běžel
  probe; live gate `SourceVersion=17.44.0`, `VerifiedReleaseVersion=17.43.0`, `InstalledVersion=17.43.0.0`.
- Commit `df0455a` (38 souborů, lokálně, nic se netlačilo): kromě dávkových souborů poprvé i **25
  modulů deklarovaných v `lib.rs`, které se nikdy neuložily — HEAD se před tím nedal sestavit**. Cizí
  rozpracovaná práce (log rotace, `Contracts.cs`, `MainWindow.Workloads.cs`) v commitu není.
  `CHANGELOG.md`, `lib.rs` a `RustNativeCore.cs` přepsaly nástroje na LF — vráceno na CRLF jak měl
  HEAD, díky čemuž je diff `205/11`, `218/0`, `10/0` místo přeepsání celých souborů.

## Předchozí ověřené dávky
- 27 (17.42.0): `src/dir_walk.rs` / `spanky_get_directory_usage_utf8` — soubory, bajty, adresáře,
  reparse i depth-limit v jednom průchodu. `--catalog-audit-smoke` **40,22 → 2,81 s**, full-test
  **121,68 → 101,15 s**; oracle `os.scandir`+`os.stat` na `%TEMP%` (145 479 souborů, 22 249,7 MB,
  34 reparse) `parity=OK`; zrušení i depth-limit = **žádný verdikt**. `ClearVerifiedAsync` zůstává
  managed (potřebuje cesty).
- 26 (17.41.0): read-back schématu + `spanky_read_service_registry_utf8` (6 sloupců, jeden open) pro
  4 čtenáře; `PARITY checked=783 mismatch=0`, 220 služeb `7,09 vs 9,26 ms`, `powerMs=1` ve 32/34.
- 25–1 (17.40.0 … starší): `gpuMs` **114–168 → 7–9 ms** filtrem už v `SetupDiGetClassDevsW`
  (neznámá třída **není chyba** → guard); 24 (17.39.0) 24 míst + `ReadCimRows` →
  **223,41 → 109–117 ms**; 22 `file_meta.rs`, 21 `authenticode.rs`, 20 `wmi_events.rs`,
  19–1 tachometr, NIC TSV, MediaConnectState, Memory Compression, SystemRestore, inventář disků
  bez admina, .NET 10→11.

## Otevřené
- **Záměrné managed fallbacky:** `user32` (okénka volání WinUI), `gdi32`, message pump, tray menu,
  HID feature report a process-wait jsou event-driven — Rust hop tam latenci přidává, ne ubírá.
  Po prověření zamítnuty bulk `net_adapter_cim` a přepis parse TSV.
- **Dávka C (mutace, jen s výslovným souhlasem):** `CreateRestorePoint`, MMAgent Enable/Disable,
  binding enable/disable, `ApplyRegistryValues` put, pagefile `Win32_ComputerSystem` `Put`,
  `advapi32` tokeny/služby — vždy s read-back a důkazem vratnosti.
- Debloater úplně nakonec; MTU setter bez důkazu persistence neměnit; čtyři `Never` v power plánu
  (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE` na AC) beze změny.
- `--keyboard-activation-smoke` a `--section-tab-smoke` závisí na reálném foreground → při selhání
  ověřit `*-audit.ps1`. Ve `RustNativeCore.cs` zůstávají dva volané-nikoli
  `TryReadServiceRegistryCell` / `…Number` (souběžná relace je potřebuje).
  `src/SpankyOptimizer.Core/Contracts.cs` a `MainWindow.Workloads.cs` **neupravovat** — cizí práce.
