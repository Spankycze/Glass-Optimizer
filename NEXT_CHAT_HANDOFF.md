# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.94.0`, VerifiedRelease `17.93.0`, Installed `17.93.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,95 MB, SHA256
  `A503F54A1592E41E0BE0D4287D9683A3DC6232A7C9A9340545340A4BD83380C6`,
  HKLM `DisplayVersion=17.93.0`, EXE `17.93.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `D715A792973E656FE1162931A481A031702D69471AB0CA4DE3EF7C4F4CA910A7`,
  708 096 B (v Program Files i ve `src/SpankyhoOptimizer/Native`),
  Runtime ABI `0x000D3600`, `RuntimePolicyAbi` `0x000D1900`, crate 13.13.0.
- Commity: `8ee5461` (91), `dc3773c` (90), `d9b6893` (89), `cbbdd7a` (88).

## Dávka 91 (vydáno jako 17.93.0) — rozhodnutí nad textem nástroje v jádře

- `tool_output.rs` odpovídá `bcdedit` `hypervisorlaunchtype Off`, BCD override
  časování, `netsh` přechodová rozhraní IPv6, label architektury CPU a výběr
  Google Drive identifikátorů ze stránky. Pravidlo žije vedle čtenáře, který
  text vyrobil, ne jako druhý `Regex` na místě volání; `-1` znamená „žádný
  verdikt“ a managed cesta rozhoduje dál.
- Důkaz: 15 auditů po všech UTF-16 jednotkách = 948 597 srovnání, 0 rozdílů,
  plus 166 výrobních tvarů. Brána 144,45 s, 24/24 + 43/43 a 92/92 cíleně.

## Program: WinUI shell + Rust core

- Schválený směr: XAML a code-behind `MainWindow*` zůstávají, takže vzhled se
  nemění ani konstrukčně; veškerá logika pod shellem (Services, stavy,
  rozhodování, registry/JSON/WAL, I/O a tool-volání) jde do Rustu po
  ověřitelných dávkách s bránou a instalací.
- Po rozhodování (89-91) následují kodeky (povinný předpoklad: ruční strict
  JSON reader – crate `serde_json` nemá), nakonec orchestrace I/O. Ochranná
  pravidla (`PrivilegedActions`, `ServiceSafetyService`, `TaskSafetyService`,
  `IsProtectedPackageName`) zůstávají čitelná v managed volajícím; jádro u nich
  může leda odpovědět s managed fallbackem, ne je nahradit.

## Další krok

- Dávka 92 = kodeky, které zatím potřebují tabulku ze standardní knihovny:
  `CleanPowerShellMessage` (entity `WebUtility.HtmlDecode`),
  `DnsResolverCatalogService.ParseUpstreamSource` (`Uri.TryCreate`/`uri.Port`),
  `ExecutableOf` (`ExpandEnvironmentVariables`) a JSON v admiss/resolver
  denících. Předchozí měření: `PublisherDisplayName` 3 ms mimo registr,
  21 resource-map fallbacků, kodér trvalých cache ≤ 7 ms z 62 ms pasu.
- Co zbývá: `drivers` a `repair-scan` také běží ve zděděném toku a ušetřily by
  ~350 ms, ale přišly by o tvrdé zabití child procesu (45 s / 2 min). Nejdřív
  musí existovat v-process náhrada toho zabití.
- Mutace a streamované akce zůstávají procesové záměrně – tam izolace pádu a
  zabití při timeoutu nesou užitek.
- Dluží uživatel: reálný čas otevření Debloateru po 17.93.0 a vizuální
  potvrzení bliknutí při otevírání/zavírání (17.77.0/17.78.0).

## poučení pro příště

- Nová ABI brána se musí ověřit z restartované DLL: `spanky_native_version()`
  zůstalo na `0x000D3500`, i když C# požadovalo `0x000D3600` – port by byl
  napsaný, změřený a nikdy nepoužitý. Sonda, která volá export přímo (bez
  brány), to odhalí hned na prvním řádku výstupu.
- Sonda musí číst jako výroba, ne jako sizing dotaz: `write_text` vrací počet
  bajtů bez NUL, ale odpověď na dotaz s null bufferem je `déle+1`, takže
  prázdný (legnej) výsledek má kód `-1` – přesný kód „žádný verdikt“. Velký
  buffer jako volající se ptá až po verdiktu a kolizi nikdy neudělá.
- Portované regular expression se dokazuje auditem po všech jednotkách, ne
  výběrem vzorků: 65 535 jednotek × třída (mezera, zakončení řádku, pozice ve
  slově, pozice číslice) ukáže i to, že odmítání je přesně zdokumentovaná
  třída. Odmítnutí ASCII jednotky musí být vysvětlené (zde osamocený `CR`).
- Fail-closed model třídí celé třídy najednou: `(?im)` kotvy selhávají na
  `CR`/`U+0085`/`U+2028`/`U+2029`, `IgnoreCase` na jednotkách, kde se horní a
  dolní model shoduje na ASCII-letter-ness rozdílně, `\d` na Unicode číslicích
  mimo ASCII. Odmítnout celou třídu, nikdy nehádat.
- Czech output is a coverage argument, not an edge case: `Zakázáno` / `Vypnuto`
  v `netsh` zůstávají provable, protože jednotkový fold je pokryje; při
  portování `Regex` tohle rozhoduje, jestli konverze na českém stroji vůbec
  něco pokryje.
- „Nic už nezbylo“ lze tvrdit až po mechanickém výčtu (68 míst
  `ProcessRunner`/`PrivilegedProcessRunner`, primární cesta × `…Fallback…`),
  ne z paměti – výčet našel další port (dávka 85). „Předem zamítnuto, neměřit
  znovu“ bez sondy je nejdražší druh omylu.
- Export mutace nemá sizing mód – dotaz bez odpovědi by mutaci přesto vykonal a
  mlčel o ní; marker `-1` znamená „žádný verdikt“ (detaily 83/84/91 v
  auto-memory). Uzavřít kandidáta lze i aritmetikou z výrobních časů
  (`summaryMs` vs `totalMs` téhož pasu), PowerShell mikrobench nadhadnotí
  smyčku o dva řády a agregátor musí vyloučit `ageMs` a `*SMOKE_OK` bursty.
- Pravidlo, které jen třídí text, se překládá jednosignálním horním foldem:
  `char::to_uppercase()` umí vícesignálovou expanzi (`ß` → `SS`), kdežto
  ordinal-ignore-case počítá s jedním znakem – bez omezení by se needle mohl
  narodit expanzí, které managed pravidlo nevěří.
- Sonda musí počítat odmítnutí dvojitě: kolikrát jádro neodpovědělo a kolikrát
  z toho managed cestu vůbec zajímala; ASCII-vs-ne-ASCII rozdělení odhalí
  helper, který sliboval prázdný text pro null a vrátil `None`.
- `build-release.ps1` pouze přes `pwsh` 7, výstup mimo `artifacts/` (maže se),
  verdikt v `.ai-state/LAST_RELEASE_CHECKPOINT.json`; chybějící `RELEASE_OK`
  je jediný důkaz, že nic nevyšlo. `Add-Type` má vlastní referenční sadu –
  v sondě používat běžnou `class`, `-Verb RunAs -Wait -PassThru` nechává
  `ExitCode` prázdný, install dokazují EXE FileVersion, hash DLL a HKLM.

## Neměnit

- Pravidla jsou v `AGENTS.md` (čtyři hodnoty `Never` v
  `PerformanceProfilesService` i `PowerPlanGuardService.BuildGuardScript`,
  žádná diagnostická UI, žádné živé zásahy, CoreTests 9 zdrojů / 116 testů,
  QualityTests 43). Soubory, kterých se netýkat:
  `Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`,
  `WindowsModernizerService.Part03.cs`.

## Postup cyklu

Změna → cílený důkaz (zkompilovaná sonda na `src/.../Native/*.dll` pod `pwsh`,
tvary vstupů z výrobních dat, vyčerpávající audit třídy znaků) → blok CHANGELOG
**před** bránou → commit → `build-release.ps1` pod `pwsh` 7 s výstupem mimo
`artifacts` → `--silent-install` přes UAC → EXE/HOST/DLL/HKLM →
`get-live-project-state.ps1 -AsJson` → řádek 1 WORK_PROGRESS na nové Source
číslo → record commit → 0 dirty.
