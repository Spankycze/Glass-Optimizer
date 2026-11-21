# NEXT_CHAT_HANDOFF

Stav 21. 11. 2026 ~21:55 (live gate, Spankyvole):
- **Zdroj 17.42.0**, **ověřené vydání 17.41.0**, **instalováno 17.41.0.0**
  (`VERIFIED_CHECKPOINT_DESKTOP_HASH`, `DesktopInstallerCount=1`,
  `SourceHasUnreleasedChanges=true` = jen cyklový bump po bráně).
- Brána dávky 26: `RELEASE_OK total=133,75s`, `RELEASE_END_TO_END 162,50s`,
  `RELEASE_PERF_HISTORY_OK records=12` (žádný regression flag), CoreTests **116/116**,
  release-policy **24/24**, QualityTests **43/43**, `build-test.ps1 -Full -Force` →
  `BUILD_CHECKPOINT_OK kind=test-full built=17.41.0` (121,68 s, 41 smoke bez selhání,
  `--catalog-audit-smoke` 40,22 s).
- Installer SHA-256 `7629D6B1AFBE827D2427720FFCA9136ACF90E207EAD1751DC797D0CDED40A7A8`,
  `INSTALL_EXIT=0`, HKLM `Glass Optimizer 17.41.0`, `APP_VERSION=17.41.0.0`,
  nainstalovaná `Spanky.NativeCore.dll` sha
  `951269BB4E99E0A4350012D7999E996EC761FDD7A9D584182B9BF4709E2694CB` = **táž binárka**
  proti které běžel parity probe i plný gate. Runtime ABI **`0x000D2000`**,
  `RuntimePolicyAbi` zůstává `0x000D1900` (aditivní, staré DLL → `EntryPointNotFoundException`
  → fallback). `FILEVERSION` native DLL je prázdná i u předchozích vydání (žádný version
  resource) — verze se určuje z `SpankyhoOptimizer.exe` a HKLM.
- Dávka 26 = dva horké read-path porty (detail v `WORK_PROGRESS.md` / CHANGELOGu 17.41.0):
  `spanky_get_active_power_scheme_name_utf8` (název aktivního schématu jedním P/Invoke) a
  `spanky_read_service_registry_utf8(service, fields, …)` (jedno otevření klíče na službu,
  6 sloupců). Produkční log: `powerMs` **1 ms** ve 32 ze 34 vzorků (dřív 3–4). Probe nad
  nasazenou DLL: `ABI=0x000D2000`, `PARITY checked=783 mismatch=0`,
  `7,09 ms` vs `9,26 ms` managed na 220 služb, kontrakty `-1` pro traversal/prázdné jméno.
- **Read-path port je vyčerpán i po dávce 26.** Zbytek managed je event-driven (message pump,
  tray menu, HID feature report, process-wait) — Rust hop tam přidává latenci, ne ubírá.
  Další kroky jen na výslovný pokyn: Dávka C (mutace — `CreateRestorePoint`, MMAgent, binding,
  registry put, pagefile `Put`) a úplně nakonec Debloater.
- Ověřeno i na **nainstalované** produkční appce (4 read-only smoke, elevovaně, žádná instance
  přitom neběžela): `--hardware-identity-smoke`, `--system-cold-render-smoke`, `--startup-smoke`,
  `--section-smoke` všechny `exit=0`, `powerMs=1` na každém snapshotu, 0 `[WARN]/[ERROR]`.
- `--keyboard-activation-smoke` padl na exit 81 (ztráta focusu okna, známé flaky);
  `keyboard-activation-audit.ps1` → `KEYBOARD_ACTIVATION_AUDIT_OK ms=5603.5` a
  `section-tab-audit.ps1` → `SECTION_TAB_AUDIT_OK ms=2790.4`, pak celý gate prošel.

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
- Worktree dávek 22–26 **není commited** (255+ untracked CoreTests dat); žádné destructive git operace, žádné živé NIC/DNS/registry/driver/service zásahy, žádná RAM cleanup.
- Komunikace česky, stručné reporty o reálných změnách.
