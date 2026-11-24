# RESUME - current work only

Updated UTC: 2026-11-24T18:11:00Z
Source: 17.117.0
Installed: 17.116.0.0
Task: Dávka 114 - record commit

## Where work stopped
Release 17.116.0 je ověřený a nainstalovaný; zbývá record commit a project paměť.

## Exact next action
Vytvořit record commit dávky 114, uložit project auto-memory a pokračovat dalším jádrem.

## Completed
- ABI 0x000D4A00, crate 13.34.0, bounded top-30 ranking v Rustu; obsahový commit 3f0fd4b.
- Native-first produkční cesta bez mezi pole; původní managed fallback zachován.
- Probe nad zdrojovou i nainstalovanou DLL: 4096 scénářů, 513305 řádků, 0 rozdílů.
- Benchmark zdrojové cesty: 89.703 -> 32.520 ms (2.76x), alokace
  37600040 -> 27840040 B (26 % méně).
- Strict brána RELEASE_OK total=175.52s; CoreTests 116/116 a QualityTests 43/43.
- Silent instalace přes UAC exit 0; EXE/RuntimeHost 17.116.0.0, HKLM 17.116.0.
- DLL SHA 8E1D219644BBD949ACDB96F815CB253E3DAE9ADE0C2AD695D677D99CF93B6E4E,
  840704 B; zdroj a instalace mají stejný hash.

## Pending
- Record commit a project auto-memory dávky 114.
- Inventura dalšího čistého managed jádra; BoundedLruCache je teprve kandidát.

## Files
- native/Spanky.NativeCore/src/activity_process_ranking.rs
- src/SpankyhoOptimizer/Services/RustNativeCore.ActivityProcessRanking.cs
- src/SpankyhoOptimizer/Services/ActivityProcessSnapshotService.cs
- devtools/probe-activity-process-ranking-native.ps1

## Evidence
- .ai-state\LAST_RELEASE_CHECKPOINT.json
- .ai-state\release-17.116.0.log
- Checkpoint desktop hash: {"sha256":"C87A06FCE89AF89D6C26A48E60F7ACDC7943E32B2B16C76265F1B148C2C9B9B1"}
- Verified release: {"version":"17.116.0","releaseReport":null,"deploymentReport":null,"installer":"C:\\Users\\spnka\\Desktop\\Glass_Optimizer_Setup_Compact.exe","sha256":"C87A06FCE89AF89D6C26A48E60F7ACDC7943E32B2B16C76265F1B148C2C9B9B1","payloadVerified":true,"installedVersion":"17.116.0.0","validationReport":null,"releaseLog":".ai-state\\release-17.116.0.log","source":"verified-live-state-after-install"}

## Freshness warnings
- Source 17.117.0 differs from verified/installed 17.116.0; automatic bump is not a new build.
- Installed version always comes from get-live-project-state.ps1 -AsJson.

History: .ai-state/resume-history.jsonl and SESSION_HISTORY.md. Read only when needed.
Use ai-workflow checkpoint with Summary, NextAction, Done, Pending and Evidence after each meaningful batch.
