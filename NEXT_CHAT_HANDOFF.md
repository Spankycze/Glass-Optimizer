# NEXT_CHAT_HANDOFF

Stav 21. 11. 2026 ~23:30 (live gate, Spankyvole):
- **Zdroj 17.44.0**, **ověřené vydání 17.43.0**, **instalováno 17.43.0.0**
  (`VERIFIED_CHECKPOINT_DESKTOP_HASH`, `DesktopInstallerCount=1`,
  `SourceHasUnreleasedChanges=true` = cyklový bump po bráně).
- **Dávka 28 = vydání 17.43.0, zacommitováno lokálně `df0455a`:**
  `StartupAndSystemServices.ReadKey` dělala dva openy a `GetValue` na každé jméno, i když
  `RegEnumValueW` dá jméno, typ i data naráz. Nové `src/reg_values.rs` + `src/ver_info.rs`:
  `spanky_read_registry_key_values_utf8(hive, view, subkey, buffer, capacity)` (řádky
  `name\tkind\tdata` po jednom openu) a `spanky_get_version_info_utf8(path, buffer, capacity)`
  (company/product/file, `version.dll`) na třech místech místo `FileVersionInfo.GetVersionInfo`.
  **Na hranici, týž proces, tutáž Release:** devatenáct reálných klíčů **1,148 vs 3,047 ms (2,65x)**,
  verze **2,115 vs 3,771 ms (1,78x)**, inventář nezměněn `apps=28 system=54 total=82`;
  parita `ROWS checked=16 ok=16` proti `winreg` (obojí WOW64 view), sweep druhů 66/9/158/65/7/1.
  Detaily měření i obou defektů jsou ve `WORK_PROGRESS.md`. Commit poprvé zahrnul **25 modulů
  deklarovaných v `lib.rs`, které se nikdy neuložily** — HEAD se před tím nedal sestavit.
- **Dva defekty chytil probe, ne kompilátor:** MULTI_SZ stíral reálný prázdný člen pairu
  (`PendingFileRenameOperations`, 33 proti 34); `HARDWARE` hodnota deklarující `REG_DWORD` ale
  enumerující se jako 1 bajt teď dostane **žádný verdikt** místo nula-padded čísla.
- **Dvě fixnutí mimo původní rozsah, oba blokovaly bránu:** `spanky_get_named_process_aggregate_utf8`
  změřilo snapshot a jednou ho naplnilo — pod churnem procesů naplnění řeklo „potřebuju víc" a vrátilo
  `-1` → `Capture` selže zavřeno → **exit=72**. Teď opakuje na požadovanou velikost (4×, 16 MB):
  **183/400 bez verdiktu → 1/400** pod `cmd.exe` churnem.
  `spanky_try_read_ntfs_trim_state` považoval **neexistující** `NtfsDisableDeleteNotify` za
  neměřitelné → po 24h exspiraci cache padl state-accuracy audit (`storage.trim`, **exit=51**).
  Absentní hodnota = dokumentovaný default `0` = TRIM zapnuto; oracle
  `fsutil behavior query DisableDeleteNotify` = `NTFS = 0`, export odpoví `enabled=1`.
- Brána: `build-test.ps1 -Full -Force` → `BUILD_CHECKPOINT_OK kind=test-full built=17.43.0` (91,29 s),
  CoreTests **116/116**, QualityTests **43/43**, `build-release.ps1` → `RELEASE_OK total=107,44s`,
  `cargo fmt` + `cargo clippy --release` čisté. Installer SHA-256
  `11AD5F387A22FED9AE1080EEC0D1044E979F747A3B588B295EB6342587F34C43`, `INSTALL_EXIT=0`,
  `APP_VERSION=17.43.0.0`, HKLM `Glass Optimizer 17.43.0`, nainstalovaná
  `Spanky.NativeCore.dll` `0D77070E7B1C4E8CC73C50F784574683AFF9E1441AD5C6CD3C26A792911FFA50` =
  táž binárka proti níž běžel probe; **na nainstalované DLL ověřeno** `ABI 0x000D2200`,
  33 řádků `NT CurrentVersion`, `winhttp.dll` → `Microsoft Corporation | 10.0.26100.10068`.
- **Runtime ABI `0x000D2200`**, `RuntimePolicyAbi` zůstává `0x000D1900`; oba nové importy jsou
  additivní → proti starší nainstalované DLL se app chová přesně jako dřív.
- `--keyboard-activation-smoke` exit=81 a `--section-tab-smoke` exit=82 při plné bráně (cizí okno
  sebere focus); `keyboard-activation-audit.ps1` → `KEYBOARD_ACTIVATION_AUDIT_OK`,
  `section-tab-audit.ps1` → `SECTION_TAB_AUDIT_OK`, třetí průchod gate prošel celých 39 smokes.
- **Další krok:** read-path má rezervu mimo přehled. Dávka C (mutace — `CreateRestorePoint`,
  MMAgent, binding, registry put, pagefile `Put`) a úplně nakonec Debloater jen na výslovný pokyn.
- **Dávka 29 změřena a zamítnuta (žádný kód v hlavně):** tree read
  `spanky_read_registry_children_utf8` nad `...CurrentVersion\Uninstall` drží paritu
  (`checked=7 bad=0` proti `winreg`), ale **C# A/B ve stejném buildu prohrál
  4,335 ms managed vs 9,374 ms native (0,46x)** — source vráceny na `df0455a`, app DLL zase
  `0D77070E…`, QualityTests 43/43, experiment uložen v `artifacts/.cache/b29_rejected_tree_read.patch`.

## Trvalá pravidla a poučení
- Před jakýmkoli tvrzením o verzi `get-live-project-state.ps1 -AsJson`; zdroj/vydání/instalace = tři různé fakta.
- 4 AC `Never` (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE`) beze změny; živý power plán jen na výslovný pokyn.
- CoreTests zůstávají 9 zdrojů / 116 případů, QualityTests 43; brány se nesmí oslabit, žádné nové testovací soubory, žádné diagnostické UI.
- **V Bash nástroji nikdy neředit PowerShell syntaxí `*>`** — tokenizuje se jako glob `*` + redirect. Použij `> log 2>&1` a `-File` s absolutní cestou.
- **`RegEnumValueW` hlásí přeplněný buffer jména I dat jedním kódem** (`ERROR_MORE_DATA`) a do obou délek zapíše požadavek → musí růst oba a opakovat týž index. Start 512 unitů na jméno místo zákonných 16 383 zvedl sweep z 1,95x na 2,65x.
- **MULTI_SZ:** stáhnout právě jeden terminator seznamu, prázdné elementy uvnitř ponechány — `PendingFileRenameOperations` má druhý člen pairu prázdný záměrně.
- **Registry přepis ≠ nastavení:** `NtfsDisableDeleteNotify` nemusí existovat vůbec; Microsoft dokumentuje default, `fsutil` ho replikuje. Neodmítej verdikt jen proto, že hodnota chybí — ale ověř to nezávislým nástrojem.
- **Dvoustupňový UTF-8 snapshot:** exporty `spanky_*_utf8` staví payload před zásahem do bufferu, při malém bufferu musí vrátit **přesné `-required`** a při NUL sizing `% required + 1`. Uvnitř exportu ještě řeš, že se seznam mezi měřením a naplněním **změní** (retry, ne `-1`).
- **Verze resource jsou ve `version.dll`,** ne v kernel32; `GetFileVersionInfoSizeExW`/`GetFileVersionInfoExW`/`VerQueryValueW`. Cross-process oracle (PowerShell vs Python) lháře kvůli živému Windows servicingu — parity dokazuj dvojím čtením téhož souboru v témž okamžiku.
- **Měř na hranici, ne v UI:** `startup-render ms≈2,2 s` řídí okno a proces, ne čtení; z toho neprohlašuj „rychlejší appka“. V ctypes srovnání pozor na vlastní overhead — `bytes(BUF)` kopíruje celý buffer (faux výsledek 0,431 vs 0,253 ms), použij `ctypes.string_at(BUF, wrote)`. **Rozhoduje až C# A/B ve stejném buildu:** Python `winreg` oracle nad dávkou 29 dal 1,79x ve prospěch Rustu, realita `Microsoft.Win32.Registry` je 4,335 vs 9,374 ms (0,46x) a port se proto nezavedl. Tvar, kde managed dělá přesně N point lookupů, snapshot neporazí.
- **Build native není byte-reprodukovatelný:** `build-native.ps1 -Release` ze **stejných** zdrojů dal `DA01C1EB…` při téže velikosti 627 712 B oproti commitnuté `0D77070E…`. Shoda `sha256` dokazuje jen okopírování téhož artefaktu (build → app → installer → Program Files), ne shodu zdrojů.
- **SetupAPI nástrahy:** `SetupDiClassGuidsFromNameW` na neznámé jméno **nevrátí chybu** — projde s `required = 0` a nulovým GUID (fail-open). `string` v P/Invoke nikdy nedorazí jako NULL; `usize` parametry vždy `nuint`.
- **Názvy služeb nikdy neodmítat kvůli mezeře** (`unit <= 0x20` zamítl 235 jmen); `Enum` a `Parameters` otevírat nezávisle. `StreamReader` se nesmí použít pro tail rostoucího souboru (raw bytes + `Decoder(flush:false)`).
- A/B měření dělej přepnutím konstanty ve **stejném buildu**; ověř `sha256` které `Spanky.NativeCore.dll` se testovala (`bin\Release` a `app-publish` se osvěží až plným testem/releasem).
- App smoke běží elevovaně; log je `C:\ProgramData\SpankyhoOptimizer\optimizer.log`. Na tomto stroji **není PowerShell 7** → elevace přes `powershell.exe`, `-ArgumentList` jako jeden řetězec s quotovanou cestou.
- **Sdílenou poznámku `C:\Users\spnka\Documents\AI Memory\Projects\Spankyho Optimizer\MEMORY.md` nikdy neupravuj** (jiná relace); trvalá poučení jdi do Qoder auto-memory. `Contracts.cs` a `MainWindow.Workloads.cs` taky ne.
- **Patchuj C# přes Python opatrně:** v obyčejném řetězci se `\t`/`\n` expandují na řídicí znaky (v C# zdrojáku CS1010). Použij `r'''…'''`/`chr(9)`-kontrolovaný zápis a výsledek ověř `grep`em na tab.
- **Nástroje přepisují CRLF na LF:** `lib.rs`, `RustNativeCore.cs` i `CHANGELOG.md` skončily LF-only a diff měl tisíce řádků místo `205/11`. Před commitem porovnej `git diff --cached --numstat` s `--ignore-cr-at-eol` a vrať CRLF (`re.sub(rb'(?<!\r)\n', b'\r\n', data)`), jinak obrat ztěžuje slučování s cizí prací.
- **První řádek `WORK_PROGRESS.md` musí být `## <SpankyVersion> `** — kontroluje to QualityTests, takže po každém release (který bumpne zdroj) se otevírá blok nové cyklové verze.
- Worktree dávek 21–27 zacommitován (`3bebc20`), dávka 28 (`df0455a`) — bez commitu `build-release.ps1` bránu odmítl. Zůstávají cizí nesouviselé změny; žádné destructive git operace, žádné živé NIC/DNS/registry/driver/service zásahy, žádná RAM cleanup.
- Komunikace česky, stručné reporty o reálných změnách.
