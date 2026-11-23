# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson`)

- Source `17.94.0`, VerifiedRelease `17.93.0`, Installed `17.93.0.0` —
  dávka 92 je hotová a změřená, brána i instalace teprve před námi.
- Instalátor 17.93.0: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,95 MB, SHA256 `A503F54A1592E41E0BE0D4287D9683A3DC6232A7C9A9340545340A4BD83380C6`,
  HKLM `DisplayVersion=17.93.0`, EXE `17.93.0.0`.
- Nativní jádro ve `src/SpankyhoOptimizer/Native` (z davky 92): SHA256
  `A613939539C1D29884E06B8C2A62928E9064BEE0691F263F046B02DA96A63439`, 720 384 B,
  crate 13.14.0, Runtime ABI `0x000D3700`, `RuntimePolicyAbi` `0x000D1900`.
  V Program Files je ještě `D715A792…910A7` / 708 096 B z 17.93.0.
- Commity: `8ee5461` (91), `dc3773c` (90), `d9b6893` (89), `cbbdd7a` (88).

## Dávka 92 (čeká na bránu) — kodeky textu, který už volající drží

- Tři kodeky v jádře: CLIXML zpráva (`PowerShellCenterService`), třída znaku
  pro název cache balíčku (`GpuDriverService.TrySanitizeSource`), přímý
  spouštěcí soubor hodnoty `Run` (`StartupManagerService.ExecutableOf`, nové
  `startup_command.rs` s reálnou `ExpandEnvironmentStringsW`). `clixml.rs`
  obsahuje kompletní `WebUtility.HtmlDecode` (253 entit z běhové tabulky
  runtime). Managed `Regex` zůstává fallback; read-back zůstávají managed.
- Důkaz `devtools/probe-message-codecs-native.ps1`: 1 332 004 srovnání,
  0 rozdílů (22 auditů × 65 535 jednotek + 253 entit + 57 924 číselných těl).
- Časem: zpráva 1,89×, spouštěcí příkaz 4,85×, název zdroje a 63 KB zpráva
  srovnatelné. Dvě čtení fóra s uvolněním ovladače zůstala managed — 63 KB
  vstup 11,79 proti 612,21 µs (0,02×).

## Program: WinUI shell + Rust core

- Schválený směr: XAML a code-behind `MainWindow*` zůstávají, takže vzhled se
  nemění ani konstrukčně; veškerá logika pod shellem (Services, stavy,
  rozhodování, registry/JSON/WAL, I/O a tool-volání) jde do Rustu po
  ověřitelných dávkách s bránou a instalací.
- Po rozhodování (89-91) a kodekách (92) následuje orchestrace I/O. Ochranná
  pravidla (`PrivilegedActions`, `ServiceSafetyService`, `TaskSafetyService`,
  `IsProtectedPackageName`) zůstávají čitelná v managed volajícím.

## Další krok

- Dokončit davku 92: scopový commit → `build-release.ps1` → instalace →
  record commit; `SpankyVersion` bumpuje brána sama, řádek 1 WORK_PROGRESS musí
  pak sedět na `17.95.0`.
- Co z textových kodeků zbývá: `DnsResolverCatalogService.ParseUpstreamSource`
  (sémantika `Uri.TryCreate`/`uri.Port`), místa se třídou `\b` (zatím neměřená
  Unicode word class), JSON v admiss/resolver denících (crate `serde_json`
  nemá, předpoklad = ruční strict reader).
- `drivers` a `repair-scan` také běží ve zděděném toku a ušetřily by ~350 ms,
  ale přišly by o tvrdé zabití child procesu (45 s / 2 min). Nejdřív musí
  existovat v-process náhrada toho zabití.
- Mutace a streamované akce zůstávají procesové záměrně – tam izolace pádu a
  zabití při timeoutu nesou užitek. Debloater je na programu naposledy.
- Dluží uživatel: reálný čas otevření Debloateru a vizuální potvrzení bliknutí
  při otevírání/zavírání (17.77.0/17.78.0).

## poučení pro příště

- Sken po jednotkách nenahradí kompilovaný `Regex` na velkém vstupu: .NET má
  SIMD prefix, Rust smyčka platí ~10 ns na jednotku (63 KB: 11,79 vs 612,21 µs).
  Ani čistá ABI hranice (strlen + 2×126 KB copy) tam nedá víc než ~0,16× —
  kandidát se musí měřit, ne odhadovat, a zamítnutí bez sondy je omyl.
- Rychlá cesta, která je prokazatelně totožná, patří do sdíleného helpera:
  `fold_unit` řeší ASCII aritmetikou (0x61-0x7A o 0x20), zbytek přes
  `char::to_uppercase()`; zlevní tím každý ignore-case sken v jádře a identitu
  potvrdily stejné vyčerpávající audity.
- Sonda musí napodobit hranici facade, ne jen pravidlo: facade odmítne text s
  vnořenou NUL dřív, než překročí ABI (řetězec je NUL-ukončený), takže bez
  stejného guardu hlásí fiktivní rozdíly.
- Tabulku standardní knihovny se bere ze běžícího runtime, ne z paměti —
  `HtmlEntities.s_lookupTable` reflective (253 párů, `Dictionary<ulong, char>`,
  klíč se balí big-endian a jména delší než 8 jednotek dostávají klíč 0).
- Edit/sed umí překlopit celý CRLF soubor na LF a vyrobit dif 7 383/7 305 řádků
  (`lib.rs`); po každé takové úpravě `git diff --numstat` a srovnání s
  `git cat-file blob HEAD:<path>`.
- Nová ABI brána se musí ověřit z restartované DLL: `spanky_native_version()`
  zůstalo na `0x000D3500`, i když C# požadovalo `0x000D3600` – port by byl
  napsaný, změřený a nikdy nepoužitý. Sonda, která volá export přímo (bez
  brány), to odhalí hned na prvním řádku výstupu.
- Fail-closed model třídí celé třídy najednou (osamocený `CR`,
  `U+0085/2028/2029`, jednotky kde se horní a dolní model rozcházejí, Unicode
  číslice mimo ASCII) a každé odmítnutí ASCII jednotky musí být vysvětlené.
  Export mutace nemá sizing mód – dotaz bez odpovědi by mutaci přesto vykonal.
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
