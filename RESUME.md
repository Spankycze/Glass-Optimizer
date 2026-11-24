# RESUME - current work only

Updated UTC: 2026-11-24T19:28:41.5456329Z
Source: 17.119.0
Installed: 17.118.0+b6cad073d55f221c99250b924e9c50a570bebde5
Task:  | none

## Where work stopped
Davka 117 prenesla AiDriverAutomationPolicy do Rust NativeCore za ABI 0x000D4D00 a crate 13.37.0. Devet scalar exportu, native-first C# s funkcim managed fallbackem. Probe 36906 porovnani, 0 rozdilu; CoreTests 116/116, QualityTests 43/43 a vsechny ctyri produkci projekty v Release prosly. Strict release jeste nebyl spusten.

## Exact next action
Vytvorit scopovany content commit davky 117, spustit strict build-release.ps1, overit RELEASE_OK a checkpoint, potom nainstalovat SHA-verified Compact pres UAC a vytvorit record commit.

## Completed
- Rust jadro ai_driver_automation.rs a C# FFI most

## Pending
- Content commit davky 117

## Files
- native/Spanky.NativeCore/src/ai_driver_automation.rs

## Evidence
- .ai-state/BUILD_CHECKPOINT.json
- Verified release: {"version":"17.118.0","releaseReport":null,"deploymentReport":null,"installer":"C:\\Users\\spnka\\Desktop\\Glass_Optimizer_Setup_Compact.exe","sha256":"DC26ADCB9481AD500CEC83C6791D47BF48D2F9EED3992BBA0764F0D4BD835F40","payloadVerified":true,"installedVersion":"17.118.0+b6cad073d55f221c99250b924e9c50a570bebde5","validationReport":null,"releaseLog":null,"source":"successful-build-checkpoint-history"}

## Freshness warnings
- Source version differs from released version; an automatic next-version bump is not a new verified build.
- Ignored 3 historical build-status entries; verify active versions with get-live-project-state.ps1 -AsJson.

History: .ai-state/resume-history.jsonl and SESSION_HISTORY.md. Read only when needed.
Use ai-workflow checkpoint with Summary, NextAction, Done, Pending and Evidence after each meaningful batch.