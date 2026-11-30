# NEXT_CHAT_HANDOFF

## Živý stav

- Live gate 30. 11. 2026 v 19:51 (+01:00): Source `17.173.0`,
  VerifiedRelease `17.172.0`, Installed `17.172.0.0`.
- Ověřený desktop installer má SHA256
  `0273F7C48092D8A8138004CA1FADF7F61DA767CAD4C80F261F23D53AA49B1053`
  (47,82 MB, `RELEASE_OK total=120,48 s`).
- `SourceHasUnreleasedChanges=true`; Source `17.173.0` zatím není vydaný.

## Hotovo

- **17.173.0 odstraněná vrstva síťové analýzy:** rekord
  `NetworkAnalyzerStatus`, pět cache polí (`_networkCache`, `_networkCacheAt`,
  `NetworkGate`, `_networkInFlight`, `_networkGeneration`) a reset
  `AdvancedCenterService.InvalidateNetworkAnalyzer` jsou pryč. Čtecí
  `GetNetworkAnalyzerAsync` byla vyřazena v 17.172.0, takže cache nikdo nečetl a
  zbývala jen tři volání resetu (dvě v `DnsProfileService` po aplikaci DNS a po
  rollbacku, jedno v `SystemInsightService.InvalidateNetwork`). Odebrán i nepoužitý
  parametr `invalidateAnalyzer`; oba volající, kteří předávali `false`, zůstávají
  se `dropPersistent: false` a chovají se stejně. 22 smazaných a 3 přepsané řádky,
  chování, UI ani nastavení Windows se nemění.
- **17.173.0 účet publikovaného API:** `quality-reviewed-api-retirements.txt` má
  495 záznamů výhradně v přesném tvaru baseline: 57 zkrácených řádků přepsáno,
  5 řádků mimo povrch `SpankyhoOptimizer.Core` ponecháno jako komentář a 181
  doplněno (110 typů zcela odebraných v kolech mrtvého kódu, 71 jen změněných
  signatur živých členů). `api-compat-gate.ps1` pak končí `API_COMPAT_OK
  unreviewed=0 reviewedRetirements=495 added=133` s exit `0`.
- **17.172.0 fix brány `3f518cb`:** testovací fixtury instalátoru se zakládají v
  reálném uživatelském TEMP, ne v `$env:TEMP` přesměrovaném `dev-perf-env.ps1`.
  Zvýšený podprocess je ověřoval proti vlastnímu `GetTempPath()` a fail-closed
  zamítl exit `32`; izolace instalátoru se neměnila.
- **17.172.0 vydán a nainstalován:** brána `RELEASE_OK total=120,48 s`,
  `VERSION_BUMP_OK 17.172.0 -> 17.173.0`, Compact `--silent-install` nainstaloval
  EXE `17.172.0.0`, HKLM `17.172.0` a DLL `1 053 696 B` se SHA256
  `64F0E42D…903E4` shodnou se zdrojovou.
- **17.172.0 mrtvý kód:** 1 444 řádků a 61,3 KB v 64 souborech (celý
  `ShellToolkitService.cs`, 95 členů v HEAD-čistých souborech,
  `WindowsActions.ClearTempAsync`). Kandidát „analýza PowerShell skriptů" byl
  vrácen zpět jako cizí rozpracovaná práce; ta je teď commitnutá v HEAD.
- **17.172.0 výkon:** `dir_walk` má až 4 čtenáře fronty adresářů
  (`std::thread::scope`, `Queue`+`Condvar`, crate `13.89.0`) a TEMP sweep je
  native-first přes ABI `0x000D7E00` a `spanky_sweep_temp_files_utf8`
  (`temp_sweep.rs`, crate `13.88.0`). V témž Source dále platí: UDP dotazy
  (`0x000D7D00`), ICMP (`0x000D7C00`), interrupt inventůra
  (`0x000D7500`), DISM fallback a vývojová cache na C: v
  `%LOCALAPPDATA%\SpankyDevCache`.

## Ověření

- Po 17.173.0 zásahu: Release build `Počet chyb: 0` (35 existujících upozornění),
  CoreTests `116/116`, QualityTests `43/43`, `api-compat-gate.ps1` `API_COMPAT_OK`
  (exit `0` zjištěn přes `PIPESTATUS`, ne přes `| tail`),
  `git diff --ignore-cr-at-eol --numstat` = zásah jen do pěti zdrojových souborů.
- `dir_walk` A/B (`DIRWALK_PARITY_OK trees=5`): `%TEMP%` `85,9 → 27,2 ms` =
  `3,16×`, registr LocalAppData `941,9 → 325,5 ms` = `2,89×`, `pnpm` `2,59×`,
  NuGet `1,01×`, Explorer `0,98×`.
- TEMP sweep: živý USER TEMP `2 713…2 382 ms` managed proti
  `28,2…24,7 ms` native = **96,2×** medián; sonda `PROBE_PARITY_OK` s 0 DIFF.
  `cargo test --release` `175/175`, clippy a fmt čisté.
- Feature parity `3/3`, UDP parity `7/7`, C# wrapper `4/4`,
  `--dns-benchmark-smoke` exit `0`, startup smoke `218/229` a `207/216 ms`
  proti baseline `195/217 ms` (runtime zlepšení cache není prokázáno).
- Neověřeno záměrně: vizuální stav aplikace po instalaci (apliku se nesmí ručně
  spouštět mimo povolený instalátor) a push/PR/merge (nebyly požadovány).

## Další krok

- Odblokováno: odstranění analýzy PowerShell skriptů. `PowerShellCenterService.Part02.cs`
  má v HEAD 878 řádků včetně interního enginu, ale `AnalyzeScriptsAsync` a
  `ScriptHealthFinding` zůstávají bez volajících. Stále jen na výslovný pokyn, a
  do účta pak zapsat i generované členy obou typů.
- Source `17.173.0` je zatím nevydaný; release, instalaci, push, PR a merge nedělej
  bez výslovného pokynu. Před vydáním musí v CHANGELOGu zůstat blok `## 17.173.0`
  a řádek 1 WORK_PROGRESS musí sedět na `SpankyVersion`.
- `.ai-state/public-api-core.txt` je vědomě zastaralý (133 nových řádků surface);
  `-UpdateBaseline` by smazal důkazy o odebraných signaturách, takže ji nezapusť.
- Před dalším mazáním porovnej `git show HEAD:<path>` s pracovní kopií (jiné sezení
  commituje průběžně) a rozsah členu počítej po znacích bez řetězců. Průkaz čistě
  delečního zásahu je `git diff --ignore-cr-at-eol --numstat` = `0 N`.
- Lov dalšího čtecího backendu je uzavřen měřením: zbývající pomalé věci jsou
  externí nástroje, konstrukce WinUI vizuálů a launch + IPC privilegovaného workeru
  (293-416 ms ze 727 ms pasu), což je zásah do bezpečnostního modelu.

## Neměnit

- Žádné nové diagnostiky v UI, změny živého power plánu, registrů, služeb,
  NIC/DNS/MTU/RSS/TCP, firewallu, driverů, prohlížečů ani RAM cleanupu.
- Čtyři AC `Never` ponechat beze změny.
- CoreTests zůstávají 9 zdrojů/116 testů, QualityTests 43; strict bránu neobcházet.
