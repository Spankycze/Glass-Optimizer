# NEXT_CHAT_HANDOFF

Stav 21. 11. 2026 ~22:25 (live gate, Spankyvole):
- **Zdroj 17.43.0**, **ověřené vydání 17.42.0**, **instalováno 17.42.0.0**
  (`VERIFIED_CHECKPOINT_DESKTOP_HASH`, `DesktopInstallerCount=1`,
  `SourceHasUnreleasedChanges=true` = jen cyklový bump po bráně).
- **Dávka 27 = vydání 17.42.0:** `DirectorySize` ve čističi volala na každý soubor
  `File.GetAttributes` + `new FileInfo(...).Length`, i když atributy i 64bitová velikost už jsou v
  záznamu `FindNextFileW` (a navíc se materialezovaly všechny cesty). Nový `src/dir_walk.rs` +
  `spanky_get_directory_usage_utf8(root, cancel, buffer, capacity)` projde strom jednou přes
  `\\?\` prefix a odpoví soubory / bajty / adresáře / reparse / chyby / depth-limit.
  **Stejná Release konfigurace, tutáž smoke: `--catalog-audit-smoke` 40,22 s → 2,81 s** v gate
  (na nainstalované 4,28 s), celá full-test brána 121,68 s → **101,15 s**. Oracle
  `os.scandir`+`os.stat`: `%TEMP%` 145 479 souborů / 24 486 adresářů / 22 249,7 MB / 34 reparse
  `parity=OK`, native 2 398,57 ms; `NULLROOT/RELATIVE/WILD/MISSING=-1`, `TINY=-21`, zrušení abort
  ~51 ms. `ClearVerifiedAsync` (mazání) zůstává managed — potřebuje seznam cest.
- Brána dávky 27: `build-test.ps1 -Full -Force` → `BUILD_CHECKPOINT_OK kind=test-full built=17.42.0`,
  CoreTests **116/116**, QualityTests **43/43**, `build-release.ps1` → `GATE_OK` +
  `RELEASE_OK total=142,42s`, `cargo fmt` + `clippy --release --all-targets -- -D warnings` čisté,
  `criticalNever=4`. **Runtime ABI `0x000D2100`**, `RuntimePolicyAbi` zůstává `0x000D1900`.
- Installer SHA-256 `5C4A5B4F391CCBCF8F33EA3F2FC92AF8187E645BEE548A6681D7D06F064AF2E5`
  (= záznam v `RESUME_STATE.json` i Desktop kopie), `INSTALL_EXIT=0`, HKLM `Glass Optimizer 17.42.0`,
  `APP_VERSION=17.42.0.0`, nainstalovaná `Spanky.NativeCore.dll` sha
  `4D647F2A22F77B4DDEB50F42EC384423691F3272130508CB3402E12CFA135A09` = **táž binárka** proti které
  běžel oracle i plný gate.
- Předtím dávka 26 = 17.41.0 (`RELEASE_OK total=133,75s`, installer `7629D6B1…`, DLL
  `951269BB…`): `spanky_get_active_power_scheme_name_utf8` a
  `spanky_read_service_registry_utf8(service, fields, …)`, `powerMs` **1 ms** ve 32 ze 34 vzorků,
  `PARITY checked=783 mismatch=0`, 7,09 vs 9,26 ms na 220 služb. `FILEVERSION` native DLL je
  prázdná i u předchozích vydání (žádný version resource) — verze se určuje z exe a HKLM.
- Ověřeno i na nainstalované produkční appce (read-only smoke, elevovaně): 17.41.0 čtyři smokes
  `exit=0` s `powerMs=1` a 0 `[WARN]/[ERROR]`; 17.42.0 `--catalog-audit-smoke exit=0 4,28s` a
  `--cache-cleanup-smoke exit=0 1,01s`.
- `--keyboard-activation-smoke` padl na exit 81 (ztráta focusu okna, známé flaky);
  `keyboard-activation-audit.ps1` → `KEYBOARD_ACTIVATION_AUDIT_OK ms=5603.5` a
  `section-tab-audit.ps1` → `SECTION_TAB_AUDIT_OK ms=2790.4`, pak celý gate prošel.
- **Úklid tempu (pokyn uživatele):** `artifacts/.cache` zbaven 168 jednorázových probe skriptů,
  logů a zastaralé kopie installeru (308 → 260 MB). Ponecháno: build outputy `app-publish` /
  `runtime-host-publish`, `.fp` + `.sha256` fingerprinty watcheru (bez nich ztrácí no-op cache)
  a snapshot `foreign-refactor-snapshot-20261121`.
- **Další krok:** read-path má rezervu mimo přehled (nejdražší čtenáři jsou skeny s celou
  enumerací). Dávka C (mutace — `CreateRestorePoint`, MMAgent, binding, registry put, pagefile
  `Put`) a úplně nakonec Debloater jen na výslovný pokyn.

## Trvalá pravidla a poučení
- Před jakýmkoli tvrzením o verzi `get-live-project-state.ps1 -AsJson`; zdroj/vydání/instalace = tři různé fakta.
- 4 AC `Never` (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE`) beze změny; živý power plán jen na výslovný pokyn. Brána 17.41.0 hlásí `criticalNever=4`.
- CoreTests zůstávají 9 zdrojů / 116 případů, QualityTests 43; brány se nesmí oslabit, žádné nové testovací soubory, žádné diagnostické UI.
- **V Bash nástroji nikdy neředit PowerShell syntaxí `*>`** — tokenizuje se jako glob `*` + redirect. Použij `> log 2>&1` a `-File` s absolutní cestou.
- **SetupAPI nástrahy:** `SetupDiClassGuidsFromNameW` na neznámé jméno **nevrátí chybu** — projde s `required = 0` a nulovým GUID (fail-open). A `string` v P/Invoke nikdy nedorazí jako NULL: `null` i `""` jsou ukazatel na prázdný UTF-16 řetězec, kontrakt exportu musí definovat prázdnou hodnotu.
- **Dvoustupňový UTF-8 snapshot:** exporty `spanky_*_utf8` staví payload před zásahem do bufferu, při malém bufferu musí vrátit **přesné `-required`** (ne `0`/`-1`) a při NUL sizing `% required + 1`.
- **Názvy služeb nikdy neodmítat kvůli mezeře:** `unit <= 0x20` zamítlo 235 legálních jmen (`Steam Client Service`); guard je `< 0x20`, `0x7f`, separátory/wildcards, tečky, koncová mezera, délka > 255.
- **`Enum` a `Parameters` se musí otevírat nezávisle** — `if`/`else` výběr jednoho podklíče nikdy nepřečetl `ServiceDll` (`mismatch=219`).
- `usize` parametry v P/Invoke vždy `nuint`; `StreamReader` se nesmí použít pro tail rostoucího souboru (raw bytes + `Decoder(flush:false)`).
- A/B měření dělej přepnutím konstanty ve **stejném buildu**; ověř `sha256sum` které `Spanky.NativeCore.dll` se testovala (`bin\Release` se osvěží až plným testem/releasem).
- App smoke běží elevovaně; log je `C:\ProgramData\SpankyhoOptimizer\optimizer.log`. Na tomto
  stroji **není nainstalovaný PowerShell 7** (`pwsh` chybí) →elevace přes `powershell.exe` a
  `-ArgumentList` jako jeden řetězec s uvnitř quotovanou cestou, jinak `-File` se rozpadne na
  mezerách a skript ticho neběží.
- **Sdílenou poznámku `C:\Users\spnka\Documents\AI Memory\Projects\Spankyho Optimizer\MEMORY.md` už nikdy neupravuj**; trvalá poučení jdi do Qoder auto-memory.
- **Patchuj C# přes Python heredoc opatrně:** v `'''…'''` řetězci se `\n` a `\t` expandují na
  skutečné řídící znaky, což v C# zdrojáku rozseká `'
'` na dva řádky (CS1010/CS1011/CS0443). Použij `r'''…'''` nebo Edit nástroj.
- **První řádek `WORK_PROGRESS.md` musí být `## <SpankyVersion> `** — test
  `Bundled_changelog_latest_heading_matches_release_version` to kontroluje, takže po každém
  release (který bumpne zdroj na další verzi) se otevírá blok nové cyklové verze.
- Worktree dávek 21–27 **zacommitován** (`3bebc20`) — bez commitu `build-release.ps1` bránu odmítl
  (verze zdrojů mladší než CHANGELOG head). Zůstávají cizí nesouviselé změny; žádné destructive git
  operace, žádné živé NIC/DNS/registry/driver/service zásahy, žádná RAM cleanup.
- Komunikace česky, stručné reporty o reálných změnách.
