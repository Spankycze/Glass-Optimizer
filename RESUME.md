# RESUME - current work only

Updated UTC: 2026-11-24T18:28:57Z
Source: 17.117.0
Installed: 17.116.0+3f0fd4b620f122b0a109e29ea9cb56ff84758852
Task: Dávka 115 - observation politiky v Rust NativeCore

## Where work stopped
Implementation and local validation are complete; strict release and installation are pending.

## Exact next action
Review the scoped diff, commit batch 115, then run build-release.ps1 under pwsh 7.

## Completed
- ABI 0x000D4B00, crate 13.35.0, 11 observation/Overview exports.
- Native-first C# policies with functional managed fallbacks.
- Differential probe: 49,183 comparisons, 0 differences; 31 boundary, 9 raw guards, 3 fallbacks.
- Debug build, Rust Clippy without warnings, CoreTests 116/116, QualityTests 43/43.

## Pending
- Scoped content commit and strict release gate for 17.117.0.
- SHA-verified Compact silent install, EXE/RuntimeHost/Core/DLL/HKLM verification.
- Live gate, Source 17.118.0 heading alignment, record commit and project memory.

## Files
- native/Spanky.NativeCore/src/observation_policies.rs
- src/SpankyhoOptimizer/Services/RustNativeCore.ObservationPolicies.cs
- devtools/probe-observation-policies-native.ps1
- CHANGELOG.md, WORK_PROGRESS.md, NEXT_CHAT_HANDOFF.md

## Evidence
- .ai-state\BUILD_CHECKPOINT.json
- Verified release remains 17.116.0; source 17.117.0 is not installation evidence.

## Freshness warnings
- Source version differs from released version; an automatic next-version bump is not a new verified build.
- Verify active versions with get-live-project-state.ps1 -AsJson before any status claim.

History: .ai-state/resume-history.jsonl and SESSION_HISTORY.md. Read only when needed.
