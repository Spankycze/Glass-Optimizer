# Spankyho Optimizer — aktivní pravidla OpenCode

- Use one relevant native or global skill only when needed. Project safety, tests, release requirements and current user instructions remain authoritative. Do not change providers/models automatically or create unnecessary agents.

**Používej aktuální stav projektu, ne historický release report.** Jediný aktivní stavový dokument je `STATE.md` (od `17.173.0` v něm sloučeno devět dřívějších souborů); při předání přepiš zastaralé pasáže, nepřidávej celou historii. Instalovanou verzi určuj přes live gate.

Původní úplný historický soubor: `%USERPROFILE%\.config\opencode\agent-history\Spankyho_Optimizer.AGENTS.original-86bf0014.md`. Čti pouze při konkrétní potřebě staršího rozhodnutí či regrese; ne jako aktuální stav.

## Stručná bezpečnostní pravidla
- Před tvrzením o verzi spusť get-live-project-state.ps1 -AsJson. Zdroj, ověřené vydání a instalovaná verze jsou odlišné skutečnosti.
- Zachovej rozdělané změny i nastavení Windows, nerozšiřuj diagnostické UI; Debloater řeš až nakonec.
- Vyžaduj skutečné měření přínosů automatické optimalizace. Změny musí být bezpečné, vratné a ověřené; žádné plošné vypínání kritických služeb/driverů.
- Zachovej čtyři uživatelem vyžádané AC Never, nezasahuj svévolně do prohlížečů ani živého power plánu.
- Nepřidávej testovací soubory/cases pro běžné změny, využívej stávající cílené testy a neobcházej žádnou striktní release bránu.

## CRITICAL: Live version check before EVERY status, continuation, or release claim
- Canonical source is `V:\ChatGPT Projects\Spankyho Optimizer` on the `Spankyvole` device; the old `C:\Users\spnka\Desktop\ChatGPT Projects\Spankyho Optimizer` path is obsolete. Do not silently use a fallback project.
- FIRST execute `pwsh -NoProfile -File 'V:\ChatGPT Projects\Spankyho Optimizer\get-live-project-state.ps1' -AsJson` on Spankyvole. Use its `SourceVersion`, `VerifiedReleaseVersion` and `InstalledVersion` as THREE DIFFERENT facts; never infer installed version from build/checkpoint/source or installer filename. If the device cannot be reached, say that the current version is unverified; do NOT promote a historical value.
- Library notes, chat summaries, search snippets, old `.ai-state` snapshots, `PROJECT_STATE.md` and previous handoffs (especially dated 2026-10-07 and versions 15.x) are HISTORICAL ONLY. Never identify them as current status. When contradictory, trust freshly observed device values and disclose any unresolved difference.
- Build-time snapshot `.ai-state/CURRENT_STATE.md` can lag a later installation; refresh the live state before reporting. Preserve all existing dirty/untracked files and Windows settings.
## Historical releases are not active instructions.
- Consult the existing project release metadata, the newest verified handoff, and the original history at the path above ONLY when needed for an explicit regression. Never infer current installed/source version from this section.

## PEVNÝ POŽADAVEK UŽIVATELE — ŽÁDNÉ DIAGNOSTICKÉ NOVINKY V UI
- Uživatel výslovně zakázal přidávat **jakékoli diagnostické panely, nové diagnostické funkce nebo informační/metrické bloky do aplikace**. Nenabízet ani nepřidávat žádné diagnostiky. Nově připravený `HW diagnostika` blok ve `MainWindow.PowerPlan.cs` byl okamžitě zrušen. Prováděj pouze skutečné produkční funkční/bezpečnostní/výkonnostní opravy a interní validaci stávajícími testy. **Debloater až úplně nakonec** — podle aktuální priority uživatele. Čtyři požadované hodnoty Never zachovat beze změny.
## PEVNÝ POŽADAVEK UŽIVATELE — ŽÁDNÉ ŽIVÉ TESTY ODBĚRU A REGISTRACE BALÍČKŮ (2026-12-02)
- Uživatel výslovně zrušil testování přidávání a odebírání Appx balíčků: **nikdy znovu neodstraňuj ani nezaregistruj aplikaci** za účelem ověření, ať už přes UI (`Debloater`, `Odebrat vybrané`, `Obnovit aplikaci`), přes `Get-AppxPackage`/`Add-AppxPackage` nebo přes `winget`. Debloater se validuje pouze čtením (inventura, risk štítky, deník existujících záznamů) a stávajícími cílenými testy. Stav stroje z 2. 12. 2026: `Microsoft.WindowsCalculator` i `4DF9E0F8.Netflix` jsou registrovány a nainstalovány pro aktuálního uživatele; ponech je tak.
## PEVNÝ POŽADAVEK UŽIVATELE — Spankyho Performance časovače (2026-10-25)
- **Nikdy bez výslovného pokynu neodstraňovat ani nenahrazovat** powercfg nastavení `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`, `SUB_SLEEP STANDBYIDLE 0` a `SUB_SLEEP HIBERNATEIDLE 0` na AC. Uživatel výslovně chce všechny čtyři hodnoty `Never` v `PerformanceProfilesService` (apply, read-back, UI popis) **i** v `PowerPlanGuardService.BuildGuardScript` (čtyři `call :ensure`). Předchozí pokus je odstranit byl chybný a byl vrácen; nevracet se k němu. Ostatní úpravy Debloateru a EPP zachovat samostatně. Bez přímého požadavku nikdy neměnit živý power plán Windows.
## Active watch and build-speed rules
- Preserve automatic source-save checks and SHA-256 no-op caching in devtools/auto-watch-check.ps1; missing inputs fail closed and input hashes must be rechecked after tests. Maintain existing 9-source/116-test CoreTests allowlist and separate Quality checks. Compile-only is not release certification. Do not add test cases, duplicate watchers, startup tasks or weaken strict release gates. For measured historical timings and source allowlists consult the inactive history at %USERPROFILE%\.config\opencode\agent-history\Spankyho_Optimizer.watch-performance-history-20261025.md only when relevant.

## CRITICAL: STOP TEST BLOAT — user directive 2026-10-25
- User explicitly objects to thousands of tests and wants NO continual addition of test files/theory cases. Keep tools/CoreTests/CoreTests.csproj as a fixed 9-source compile allowlist, measured **116/116 passing** versus former **3,372 cases** (96.6% fewer). Of the 116, **24/24** are mandatory readonly release policy and **92/92** are the latest power-plan safety regressions; QualityTests **43/43** is separate. Do not expand default compilation, add test files or repeat combinatorial cases casually; modify/consolidate existing cases only when materially necessary, and remeasure test count. The 255+ untracked other CoreTests files are intentionally preserved as working tree data; don't delete/reset them. Existing mandatory release gating criteria remain untouched.
- devtools/auto-watch-check.ps1 skips excluded legacy files and runs targeted suites only; never launch the old 3,372-case CoreTests suite. One focused watch check previously passed in 1.8s. Ordinary successful build-fast.ps1 starts the singleton watcher automatically, no manual commands or Windows autostart. Background checks skip when this project's strict release runs, so they do not compete with release compilers.
## Mandatory safety and UX
- Chat + Desktop Commander Remote ONLY, no Work. Never restart Windows, Remote Desktop Commander, Kilo, Chrome, Firefox or change browser profiles/AutoPokračuj. Installed Optimizer and its RuntimeHosts may be started, restarted and profiled for live UI measurement under the user's explicit 2026-12-01 authorization; close them again when the measurement finishes. The standing approval to install verified releases still applies. GitHub integration, status/diff, branches, scoped commits, PRs and authorized pushes/releases are allowed. Destructive checkout/reset/stash, force deletion and overwriting unrelated dirty Git work remain disallowed.
- Do not perform live NIC, DNS, Green Ethernet, Windows registry, driver or service changes. Preserve Windows defaults and user settings. Working-set eviction in the background is allowed as of 2026-12-02 (`MemoryPressureService.TryTrimBackgroundWorkingSet`, release 17.186.0, user choice "2"): soft `K32EmptyWorkingSet` only, no forced trim of other processes. RAM Guard remains an independent project and never trims the Optimizer.
- Maintain approved native Dark Glass UI and dimensions; never unsolicited UI redesign. For UI/installer mockups, icons, screenshots, SVG/PNG and typography automatically select an installed skill by intent (frontend-design for UI, apple-design or motion for depth and animation, web-design-guidelines for design review); use additional skills only when needed and use installed Playwright/Sharp/Resvg/Inkscape/ImageMagick as appropriate. Use `py -3.14` for Python, not the WindowsApps python alias. Do not add duplicate controls or extra scrollbars. User prefers simple, modern Czech UX and concise Czech reports of REAL code changes.
- Automated AI tweaking must be conservative, reversible, auditable, bounded and measured. Provide rollback/cancellation and read-back for mutating paths. No unsupported claims of CPU/RAM/FPS gain.
- Build/test meaningful software changes, not just discussion. Keep only the latest verified Compact Desktop installer. STANDING USER AUTHORIZATION (2026-10-25): always INSTALL every new fully verified strict release via SHA-verified official Compact --silent-install, through normal administrator UAC. Check installer exit, Program Files DLL version and HKLM uninstall version afterward; report failures explicitly. Installation may stop/restart Optimizer-owned processes and provision bundled features, but do not kill unrelated programs or bypass UAC. No simultaneous heavy builds.
## Lean coding and review
- For coding, review and refactoring use the smallest complete change that solves the real task. Prefer reusing proven existing code over new abstractions, wrappers, agents or dependencies.
- Inspect only task-relevant files and diffs. Remove unnecessary code only when its lack of use is verified; never discard unfinished work, requested features or user data.
- Preserve the authoritative project safety, power-plan, security and strict release gates. Verify changes with existing targeted checks; do not trade away functionality or evidence for a smaller diff.
## Rust native-core tooling
- For tasks touching native/Spanky.NativeCore, use the installed rust-analyzer LSP (OpenCode lsp enabled), rustfmt, Cargo and Clippy. Run targeted cargo check and cargo clippy only when code changes warrant it; preserve the existing strict build/release gates.
- Rust migration fast loop (from native/Spanky.NativeCore): `cargo fast-check` for type/compile checks, `cargo fast-test -E 'test(<affected-test>)'` for existing focused tests only, `cargo fast-link` for opt-in local debug DLL linking with bundled rust-lld. Never use fast aliases as release certification, never change release linker/profile, never clear useful Cargo/sccache caches or introduce new watchers. Use the existing strict release gate only when required.
- cargo-audit 0.22.2 is available for dependency-security checks. Use it only for relevant dependency/security tasks; do not trigger remote advisory updates, broad dependency upgrades or extra persistent MCP servers for unrelated work. Do not automatically reformat untouched Rust files.
## Efficient repo workflow
- Read this short AGENTS.md, the live result of get-live-project-state.ps1, and the CURRENT `STATE.md`. Its `## WORK_PROGRESS` section must start with `### <source version>` for the strict release preflight; keep the freshest work, validation and open items there and the latest release state in `## Živý stav`. When `STATE.md` grows long again, shorten or replace stale passages instead of appending history, and do not recreate the nine documents merged into it in `17.173.0`. Read older release artefacts only for targeted regressions. Historical backup archives, old build outputs and caches were intentionally deleted on the user's 2026-10-25 explicit maximal-cleanup request. They must NOT be assumed to exist or recreated just as backups; use current source and necessary restore/build on demand.
- Prefer PROJECT_INDEX.json, atlas-map.md, smart-context.ps1, repository symbols, focused ripgrep and diff-first inspection; NEVER dump large one-line JSON/logs or recursively read whole project. Do not read a full report when a small grep is enough.
- Check live Directory.Build.props, .ai-state/CHECKPOINT.json, current installer/version and existing source changes before any release; Git inspection is allowed. Use existing build-fast.ps1, build-test.ps1, dev-cycle.ps1, compiled smokes, and strict build-release.ps1 when applicable, without bypassing existing gates.
- Use ai-workflow.ps1 / TASK_STATE.json for bounded progress tracking, report real test result and next step. Preserve staged and unstaged changes, do not erase concurrent work.
- Keep each `STATE.md` section short and the whole file readable; avoid accumulating old logs, backup directories or snapshots. User requested NO backup archives, but clarified that REQUIRED DEVELOPMENT DEPENDENCIES MUST STAY installed: preserve project node_modules, NuGet restore assets, working bin/obj build outputs and graphics assets. Do not delete these again merely to save disk space. Keep essential current project data and version-control metadata, not duplicate backup copies.
## Canonical active references
- `STATE.md` `## Živý stav` + `## Hotovo`: current release/source and immediate safe next step.
- `STATE.md` `## WORK_PROGRESS`: latest source work, validation, still-open items.
- Historical backup archives intentionally deleted at the user's explicit request; do not claim these files are available.

## OpenWork – jazyk a pracovní postup

- Se zadavatelem komunikuj výhradně česky. Kód, identifikátory, názvy knihoven a příkazy ponechávej v původním technickém zápisu.
- Dodržuj všechna stávající projektová pravidla v tomto souboru.
- Šetři tokeny: nejprve vyhledej relevantní soubory a používej cílené diffy, nezpracovávej bezdůvodně celý projekt.
- Navazuj automaticky dalšími bezpečnými kroky, dokud úloha není dokončená nebo není nutné rozhodnutí zadavatele.
- Opravy ověřuj dostupnými testy a nevydávej neověřené zrychlení za prokázané.
- Nevytvářej nevyžádané logy, diagnostické dumpy ani zálohy. Git a GitHub jsou povoleny pro práci na projektu (status, diff, větve, cílené commity, PR a vydání). Před zveřejněním ověř rozsah změn, licence a nepřítomnost tajných údajů; nepublikuj nesouvisející rozpracovanou práci.

<!-- OPENWORK_BOUNDED_CONTINUATION_V1 -->
### OpenWork: dokončení již schváleného úkolu
- U vícefázového úkolu pokračuj přirozeně dalšími schválenými kroky ve stejné relaci, dokud nesplníš zadání nebo nenarazíš na skutečnou překážku. Nevytvářej opakované zprávy „Pokračuj“, nové cíle ani další relace.
- Jestliže read-only nástroj vrátí jednoznačnou opravitelnou chybu (např. přesměrování identifikátoru dokumentace), oprav parametr a opakuj tento krok nejvýše jednou. Výsledky každého nástroje ověř před závěrem; netvrď úspěch po chybě.
- Při vyčerpání limitu API, nejasných oprávněních, požadavku na další placené volání mimo schválený rozsah, opakované chybě, rizikovém systémovém zásahu nebo nejasném cíli se zastav a uveď konkrétní překážku.
- Nespouštěj automaticky další nesouvisející úkoly, instalátory ani releasy. Respektuj stávající projektová pravidla o testech, soukromí, bez zbytečných souborů a nízké režii.
<!-- OPENWORK_NO_PROGRESS_GUARD_V1 -->
### Omezení opakování a spotřeby tokenů
- Každé volání nástroje musí přispět ke konkrétnímu ověřitelnému kroku. Pokud se nic nezměnilo, znovu nenačítej stejný soubor, neposílej identický příkaz ani neopakuj stejnou opravu bez nové hypotézy.
- Při delší práci po přibližně 20 nástrojových krocích vnitřně ověř dosavadní pokrok, další nutný krok a přínos pokračování. Neposílej prázdné zprávy „Pokračuji“, neotvírej nové relace, nevytvářej checkpoint soubory ani logy.
- Jednoduché opravitelné selhání zkus napravit nejvýše jednou stejným přístupem. Po druhém stejném neúspěchu změň přístup; pokud není bezpečná alternativa, zastav se a přesně popiš blokaci. Nikdy nehlásit Done bez skutečného ověření.
- Po chybě 401/403/429 či dosažení kvóty nedělej automatické další placené pokusy. Nepřepínej modely ani poskytovatele bez schválené strategie. Respektuj schválení oprávnění a všechny stávající rozpočtové limity, zvláště Mission budget u Coder Heaven.
- Zachovej autonomní pokračování uvnitř již schváleného úkolu, ale nezahajuj nesouvisející práci, publikování releasů nebo instalační operace. Sdílej jen konečný užitečný výsledek nebo skutečnou překážku.
<!-- local-shared-memory-v1 -->
## Sdílená lokální paměť (OpenCode + GG Coder)
- Při zahájení práce načti relevantní úryvky přes Get-AIMemoryContext.ps1; celou projektovou poznámku čti jen před ověřeným zápisem nebo pokud úryvky nestačí. Obnov kontext jen při skutečné potřebě.
- Při dokončení skutečné změny aktualizuj tuto poznámku v rámci stejné práce jen o trvalé ověřené rozhodnutí nebo poučení, které dosud není v pravidlech či handoffu. Před zápisem ji znovu načti a sluč pouze relevantní bod; nepřepisuj souběžné změny ani nepřidávej duplicitní historii. Pokud není nic nového, nic nezapisuj.
- Uchovávej stručné body v češtině (max. 4 KB). Bez klíčů, tajemství, chatů, logů, starých verzí a zbytečných souhrnů. Nejnovější uživatelský pokyn, AGENTS.md a živý stav mají přednost. Žádné samostatné AI volání, subagent, watcher nebo automatické pokračování kvůli paměti.
<!-- /local-shared-memory-v1 -->

<!-- devcore-all-project-skill-language-v1 -->
## Czech skill routing
Infer confident Czech intent, including typos, inflections, mixed/missing accents and broken word boundaries. Select only relevant canonical skill IDs automatically; abstain if ambiguous. Reply in Czech unless requested otherwise; preserve source text, code, identifiers, paths, commands, evidence, model settings and safeguards. No translation model, forced shortening or unnecessary delegation. <!-- devcore-policy-lock -->
<!-- /devcore-all-project-skill-language-v1 -->

<!-- devcore-all-project-skill-maintenance-v1 -->
## Skill maintenance
Apply approved skill/MCP/agent maintenance across all projects, including RAM Guard and Spankyho Optimizer; preserve app behavior, native editor features, models/providers and project safeguards. Do not restore removed integrations (ECC, Claude Code skills, Impeccable, Animation Handbook, Diablo Research, Caveman, Heliowap, Agency Agents, Token Saver, AGZ Rust, Docs.rs MCP, OpenCode Plus/Themes/Workbench). Keep Lacuna unchanged. Use ds-* only in OpenCode/Rune, GG Coder, PandaCode or DeepAI Code with confirmed DeepSeek. Select by intent without unnecessary delegation.
<!-- /devcore-all-project-skill-maintenance-v1 -->

Use craft-anything for authorized software analysis when relevant; do not restore superseded reverse-engineering skills.

Before substantive work call Get-AIMemoryContext.ps1 in %LOCALAPPDATA%\AI Memory Tools with -Query <task>; -ProjectRoot only outside workspace, canonical -ProjectName if known, -Shared only when relevant. Read scoped evidence; no unrelated notes or extra AI calls.

<!-- automation-default-v1 -->
Automate relevant context retrieval, skill/tool selection, scoped checks and repairs, authorized continuation and verified memory commits. Prefer native tools/hooks; avoid duplicate work, extra model calls and polling. Preserve model/provider/effort, approvals, editor guards, backups and rollback. Never expand authorization or resume paused/cancelled goals without permission.
<!-- /automation-default-v1 -->

After substantive verified changes, merge durable facts into a UTF-8 draft outside vault. Use Save-AIMemory.ps1 -Read for SHA256, then Commit-AIMemory.ps1 -ProjectName <name> -ExpectedHash <read SHA256> -DraftPath <draft>. On CONFLICT reread/merge; never force. Commit verifies index and deduplicated backup; no extra backup.

## Rust validation workflow
Use matching Rust skills/rust-analyzer; scoped cargo check first, then relevant Clippy/nextest (cargo test for doctests/unsupported targets). Rust Doctor for substantive review, Shear/Machete for dependencies, Hack/Geiger/Audit when relevant. Never auto-remove dependencies or unsafe blocks. Use Hyperfine/Samply for measured regressions, Cargo Bloat for size, PGO only with representative workloads. Keep Kache sole compiler wrapper and project target/linker/release settings. No default watchers, cargo clean, full suites or release Cranelift; experimental Cranelift opt-in only.


<!-- skillopt-integration -->
## SkillOpt
Only for requested skill optimization: read .agents/skills/skillopt-sleep/SKILL.md, use shared Handoff with reviewed tasks, validate proposals before adoption. Preserve Rust skills; no secrets or unrelated history.
<!-- /skillopt-integration -->

<!-- UNSLOP-EGM-AUTO:START -->
## Selective automatic UI and architecture routing
- Auto-select `unslop` for substantial visual polish, generic AI-looking UI, typography, spacing, hierarchy or visual consistency, including Czech intent and typos. Prefer it over another design skill for that same polish phase; preserve approved UI style, functionality and existing scope. No unsolicited redesign or automatic bundled scripts.
- Auto-select `egm` suitability check only for consequential architecture, major refactors, design review or specification/code drift. If host capability/isolation is unsupported or unverified, continue normal native review without additional agents or interruption; do not claim EGM executed. Native EGM workflow must retain its approval gates; no automatic full fan-out or extra paid calls. Do not install the OpenCode V1 adapter in V2/Windows.
<!-- UNSLOP-EGM-AUTO:END -->

<!-- python-uv-first-v1 -->
Prefer uv for Python packages and environments: uv sync/add/run for uv-managed projects; uv pip install --python <existing interpreter> for compatible environments; uvx for one-off CLI tools. Preserve lockfiles and existing environments. Use python -m pip only for explicit compatibility needs; never replace pip executables or change Python versions implicitly.
<!-- /python-uv-first-v1 -->
