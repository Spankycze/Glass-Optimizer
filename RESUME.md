# RESUME - current work only

Updated UTC: 2026-11-24T17:59:00Z
Source: 17.116.0
Installed: 17.115.0.0
Task: Dávka 114 - strict release 17.116.0

## Where work stopped
Native top-30 ranking je implementovaný a ověřený; content commit ještě nebyl vytvořen.

## Exact next action
Vytvořit scopový content commit a spustit `pwsh -NoProfile -File build-release.ps1`.

## Completed
- ABI 0x000D4A00, crate 13.34.0, 16bajtové položky a bounded top-30 ranking v Rustu.
- Native-first produkční cesta bez mezi pole; původní managed fallback zachován.
- Probe: 4 096 scénářů, 513 305 řádků, 0 rozdílů, 6 boundary, 8 raw guards, 2 fallbacky.
- Benchmark produkční 30řádkové cesty: 89,703 -> 32,520 ms (2,76x), alokace
  37 600 040 -> 27 840 040 B (26 % méně).
- Debug build, Rust Clippy, CoreTests 116/116 a QualityTests 43/43 prošly.
- Zdrojová DLL SHA 8E1D219644BBD949ACDB96F815CB253E3DAE9ADE0C2AD695D677D99CF93B6E4E,
  840 704 B.

## Pending
- Strict release, SHA-ověřená silent instalace přes UAC, EXE/RuntimeHost/DLL/HKLM
  a live gate, record commit, project paměť.

## Files
- native/Spanky.NativeCore/src/activity_process_ranking.rs
- src/SpankyhoOptimizer/Services/RustNativeCore.ActivityProcessRanking.cs
- src/SpankyhoOptimizer/Services/ActivityProcessSnapshotService.cs
- devtools/probe-activity-process-ranking-native.ps1

## Evidence
- .ai-state\BUILD_CHECKPOINT.json
- Checkpoint desktop hash: {"sha256":"2D9884EB57D54EC495D89E5C25C6B6471BCDCD63D15A27A017DE9174C46940C4"}
- Verified release: {"version":"17.115.0","releaseReport":null,"deploymentReport":null,"installer":"C:\\Users\\spnka\\Desktop\\Glass_Optimizer_Setup_Compact.exe","sha256":"2D9884EB57D54EC495D89E5C25C6B6471BCDCD63D15A27A017DE9174C46940C4","payloadVerified":true,"installedVersion":"17.115.0.0","validationReport":null,"releaseLog":".ai-state\\release-17.115.0.log","source":"verified-live-state-before-17.116.0"}

## Freshness warnings
- Source 17.116.0 differs from verified/installed 17.115.0; release ještě nebyl ověřen.
- Po bumpu nastavit první řádek WORK_PROGRESS.md na 17.117.0.
- Installed version always comes from get-live-project-state.ps1 -AsJson.

History: .ai-state/resume-history.jsonl and SESSION_HISTORY.md. Read only when needed.
Use ai-workflow checkpoint with Summary, NextAction, Done, Pending and Evidence after each meaningful batch.
