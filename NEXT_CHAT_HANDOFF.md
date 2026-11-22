# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~01:52 (live gate, Spankyvole):
- **Zdroj 17.45.0** (cyklus otevřel `build-release.ps1`), **ověřené vydání 17.44.0**,
  **instalováno 17.44.0.0** (`VERIFIED_CHECKPOINT_DESKTOP_HASH`, `DesktopInstallerCount=1`).
- **Dávka 30 = vydání 17.44.0, zacommitováno lokálně:** inventura Task Scheduler v Rustu.
  `src/tasks.rs` + `spanky_get_task_inventory_utf8(enrich, cancel, buffer, capacity)` vrátí celý
  strom úloh jako řádky `path\tenabled\tstartup\tcommand` jedním průchodem; `Path`/`Enabled`/`Xml`
  se čtou přes typované COM rozhraní místo `dynamic` (každá vlastnost stála binder lookup +
  `GetIDsOfNames`) a kolekce se sbírají `IEnumVARIANT` po 64 položkách místo `Item(i)`.
  **Parita `rows=188/188 mismatch=0`** v obou režimech; **A/B 1,134x / 1,082x** ve stejném buildu,
  v aplikaci media `92 → 75 ms` a `172 → 127 ms` při 254 úlohách (`source=native`).
  300 inventářů za sebou = working set +3 MB, `gc_after=0` → žádný únik COM referencí.
  `TaskSchedulerComService.GetAll` je native-first, bez verdiktu fallbackuje na managed walk,
  po zrušení už se nespouští. Dekód `<Command>` zůstal na jednom místě (`DecodeCommand`).
- **Brána:** první průchad odmítl `changelog-current-release-is-first` (chyběl úvodní blok `## 17.44.0` v `CHANGELOG.md`), pak `RELEASE_OK total=115,73s`, oba task smokes exit=0, installer `65494A3A…`, `INSTALL_EXIT=0`. Neblokující varování `smoke-software-updater` 11 400 ms proti medianu 4 810 ms (síť, mimo tuto dávku).
- **Runtime ABI `0x000D2300`**, `RuntimePolicyAbi` zůstává `0x000D1900`; import je additivní →
  proti starší nainstalované DLL se app chová přesně jako dřív.
- **Dávka 29 změřena a zamítnuta (žádný kód v hlavně):** tree read drží paritu, ale C# A/B prohrál
  4,335 vs 9,374 ms (0,46x); experiment v `artifacts/.cache/b29_rejected_tree_read.patch`.
- **Další krok:** read-path bez známé rezervy — další smysluplný přesun je buď menší povrch, nebo
  Dávka C (mutace: `CreateRestorePoint`, MMAgent, binding, registry put, pagefile `Put`), ta jen na
  výslovný pokyn. Úplně nakonec Debloater.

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
