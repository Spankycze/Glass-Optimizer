# RESUME - current work only

Updated UTC: 2026-11-24T15:11:01.1837114Z
Source: 17.112.0
Installed: 17.111.0+c547c8343514bc91f10ddb42700868418aace624
Task:  | none

## Where work stopped
Dávka 109: CPU telemetry selection reducer je native-first, 17.111.0 vydáno a nainstalováno.

## Exact next action
Měřit AiProcessCpuEvidencePolicy jako další čistý policy kandidát; Debloater zůstává poslední.

## Completed
- ABI 0x000D4500 a crate 13.29.0
- Parita 262144 addů, 0 rozdílů
- Strict RELEASE_OK 130,43s
- Instalace exit 0; EXE/Host/HKLM/DLL ověřeny
- CoreTests 116/116; QualityTests 43/43

## Pending
- AiProcessCpuEvidencePolicy
- GPU telemetry reducer
- Debloater nakonec

## Files
- native/Spanky.NativeCore/src/cpu_telemetry.rs
- src/SpankyhoOptimizer/Services/CpuTelemetrySelectionReducer.cs
- src/SpankyhoOptimizer/Services/RustNativeCore.CpuTelemetry.cs
- devtools/probe-cpu-telemetry-native.ps1
- WORK_PROGRESS.md
- NEXT_CHAT_HANDOFF.md

## Evidence
- .ai-state/LAST_RELEASE_CHECKPOINT.json
- C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe
- devtools/probe-cpu-telemetry-native.ps1
- Verified release: {"version":"17.111.0","releaseReport":null,"deploymentReport":null,"installer":"C:\\Users\\spnka\\Desktop\\Glass_Optimizer_Setup_Compact.exe","sha256":"966495593DE77D4AD6181D16D17030732DA4490104F8FD190016F27BA8018CD6","payloadVerified":true,"installedVersion":"17.111.0+c547c8343514bc91f10ddb42700868418aace624","validationReport":null,"releaseLog":null,"source":"successful-build-checkpoint-history"}

## Freshness warnings
- Source version differs from released version; an automatic next-version bump is not a new verified build.
- Ignored 3 historical build-status entries; verify active versions with get-live-project-state.ps1 -AsJson.

History: .ai-state/resume-history.jsonl and SESSION_HISTORY.md. Read only when needed.
Use ai-workflow checkpoint with Summary, NextAction, Done, Pending and Evidence after each meaningful batch.