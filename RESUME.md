# RESUME - current work only

Updated UTC: 2026-11-24T13:59:44.6920211Z
Source: 17.111.0
Installed: 17.110.0+2140861414fd4eabe2bd98c4c83c077cbe68a62c
Task:  | none

## Where work stopped
Dávka 108 je vydáno jako 17.110.0 a nainstalováno; fan-křivka a AUTO65 RPM jsou native-first v Rustu s funkčním fallbackem.

## Exact next action
Po uložení tohoto stavu měřit CPU telemetry selection reducer; Debloater zůstává poslední.

## Completed
- RELEASE_OK 127,78s; instalace 17.110.0 exit 0; EXE/Host/HKLM 17.110.0.
- Parita 65 536 křivek + 6 080 cílů, 0 rozdílů; fan smoke 4 096/4 096.
- CoreTests 116/116; QualityTests 43/43.

## Pending
- CPU telemetry selection reducer jako další měřený kandidát.

## Files
- native/Spanky.NativeCore/src/fan_curve.rs
- src/SpankyhoOptimizer/Services/FanProfileService.Tray.cs
- src/SpankyhoOptimizer/Services/RustNativeCore.cs
- devtools/probe-fan-curve-native.ps1
- WORK_PROGRESS.md
- NEXT_CHAT_HANDOFF.md

## Evidence
- .ai-state/LAST_RELEASE_CHECKPOINT.json
- C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe
- devtools/probe-fan-curve-native.ps1
- Verified release: {"version":"17.110.0","releaseReport":null,"deploymentReport":null,"installer":"C:\\Users\\spnka\\Desktop\\Glass_Optimizer_Setup_Compact.exe","sha256":"B393A58DBA3486D90812D81D29FAE3382B8D0A66BF4C0D87EE0E836DB63FD34E","payloadVerified":true,"installedVersion":"17.110.0+2140861414fd4eabe2bd98c4c83c077cbe68a62c","validationReport":null,"releaseLog":null,"source":"successful-build-checkpoint-history"}

## Freshness warnings
- Source version differs from released version; an automatic next-version bump is not a new verified build.
- Ignored 3 historical build-status entries; verify active versions with get-live-project-state.ps1 -AsJson.

History: .ai-state/resume-history.jsonl and SESSION_HISTORY.md. Read only when needed.
Use ai-workflow checkpoint with Summary, NextAction, Done, Pending and Evidence after each meaningful batch.