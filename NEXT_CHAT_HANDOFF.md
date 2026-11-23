# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.96.0`, VerifiedRelease `17.95.0`, Installed `17.95.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,97 MB, SHA256 `842F2A1FFF38514AD9DA7C8694393700355A5C2BA4790A1A4649B290F427B65C`,
  HKLM `DisplayVersion=17.95.0`, EXE `17.95.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `DFFDEBF20E26A82D29DF9A1144CF432D6CBD993D134BB639E5C01853D69C5A92`, 733 184 B
  (shodné v Program Files, ve `src/SpankyhoOptimizer/Native` i v committu),
  crate `13.15.0`, Runtime ABI `0x000D3800`, `RuntimePolicyAbi` `0x000D1900`.
- Dávka 93 commit `be708cc`; cizí `RESUME.md` / `.ai-state/RESUME_STATE.json` /
  `resume-history.jsonl` jsem ponechal nedotčené a nezařadil je do commitu.
- Brána 137,72 s (`RELEASE_OK`), Rust 62/62, clippy čistý, místní formát jen
  u mých souborů (`tasks.rs` má předexistující drift, nedotknul jsem se).

## Co dávka 93 udělala

- Pět otázek nad textem v paměti přešlo do `tool_output.rs`: číslice
  `NTFS DisableDeleteNotify` (potřebuje `\b`), číslice `DisableLastAccess`,
  číslice stavu svazku a stavu `8dot3name` z `fsutil`, a tři pole argumentu
  `/setacvalueindex`. Volající si ponechali `int.TryParse` i managed fallback.
- `word_class_table.rs` (8 192 B) generuje
  `devtools/generate-word-class-table.ps1` a oracle je `[regex]'\b='`, ne `\w`.
  Přes celou BMP se liší právě `U+200C` a `U+200D`; s tabulkou z `\w` padly 4
  rozdíly. Hlídá to test
  `the_joiners_are_word_units_although_the_class_is_not`.
- Parita: 941 418 srovnání, 0 rozdílů (16 auditů × 62 758 jednotek + 88
  výrobních tvarů). Odmlčení 41 656, z toho 0 v ASCII.
- Trvalé pravidlo z tohoto měření: port textového pravidla nad stringem, který
  už volající drží, **nezrychluje** – vyhrávají jen porty, které odstraní
  spuštění procesu. Pátý kandidát (`ModuleVersion` z `.psd1`) proto zůstal
  managed regex; důvod je komentář u `PowerShellCenterService.CleanPowerShellMessage`
  a číslo v CHANGELOGu (6,5–7,7× pomalejší, prověrka celého textu).
- Měření time-columny: poměry 0,40–1,20× napříč osmi běhy, absolutně
  0,1–1,6 µs. Na 20 480 jednotkách 0,01–0,02×; pinned ≡ marshalled (1,9–6,5 %).

## Další krok (v pořadí, bez nového rozhodnutí)

1. `DnsResolverCatalogService.ParseUpstreamSource` ×4, `GTweakLocalScriptService`
   sken `https?://…` a `debloat-repair-log.txt` – u každého nejdřív sonda,
   jestli nahrazuje proces; regulární výraz nad stringem v paměti se neportuje.
2. `drivers` a `repair-scan`: než zůstanou ve zděděném toku, potřebují
   v-process náhradu tvrdého zabití child procesu (45 s resp. 2 min).
3. Debloater zůstává na deployment API a je poslední; reálný čas otevření
   a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
4. Cyklus: změna → cílená sonda na `src/.../Native/Spanky.NativeCore.dll` pod
   `pwsh` 7 → blok CHANGELOG **před** bránou → scopový commit →
   `build-release.ps1` pod `pwsh` 7 → `--silent-install` přes UAC → EXE/DLL/HKLM
   → `get-live-project-state.ps1 -AsJson` → řádek 1 WORK_PROGRESS na nové
   Source číslo → record commit.

## Neměnit

- Čtyři AC hodnoty `Never` (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v
  `PerformanceProfilesService` i ve čtyřech `call :ensure`
  `PowerPlanGuardService.BuildGuardScript`; živý power plán nedotknout.
- Žádná diagnostická novinka v UI; žádná nová testová souborová rozšíření
  (CoreTools 9 zdrojů / 116 testů = 24 v bráně + 92 cíleně, Quality 43 zvlášť).
- `PrivilegedActions`, `ServiceSafetyService`, `TaskSafetyService`,
  `IsProtectedPackageName` a ochranné read-back zůstávají managed.
- Žádné živé zásahy do NIC/DNS/registru/driverů/služeb, žádná RAM optimalizace.
- XAML a `MainWindow*` code-behind (vzhled) neměnit; shell zůstává WinUI 3.
