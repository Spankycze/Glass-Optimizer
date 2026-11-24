# RESUME - current work only

Updated UTC: 2026-11-24T17:37:27Z
Source: 17.115.0
Verified release: 17.114.0
Installed: 17.114.0.0
Task: Dávka 113 - AdaptiveProcessSampleMetricWindow nativně, připraveno k release

## Where work stopped
Minutové agregace procesního monitoringu jsou native-first v Rust NativeCore
za ABI 0x000D4900, crate 13.33.0. Managed fallback zůstává funkční.

## Exact next action
Vytvořit scopovaný content commit dávky 113, pak spustit build-release.ps1
pod pwsh 7 a nainstalovat SHA-ověřený Compact installer --silent-install přes UAC.

## Completed
- Probe: 4 096 scénářů, 293 020 addů, 55 425 čtení, 0 rozdílů; 19 invalid
  vstupů, 90 hraničních kombinací, 4 null guards, 3 fallback cesty.
- Benchmark: 2,682 ms managed vs 6,274 ms native; obě cesty 0 B. Port je
  architekturní, žádné zrychlení se netvrdí.
- cargo clippy -D warnings, Release Rust/DLL a .NET build, CoreTests 116/116,
  QualityTests 43/43 prošly.
- Dávka 112 je vydaná a nainstalovaná: strict brána RELEASE_OK total=124,72s,
  silent instalace exit 0, EXE/RuntimeHost/HKLM 17.114.0.

## Pending
- Content commit, strict release 17.115.0, schválená instalace a live gate.
- Po vydání aktualizovat WORK_PROGRESS, NEXT_CHAT_HANDOFF a RESUME_STATE,
  znovu spustit 116 + 43 a vytvořit record commit.
- DNS a bufferbloat zůstávají mimo cyklus; Debloater je poslední.

## Files
- native/Spanky.NativeCore/src/adaptive_process_sample_metric_window.rs
- native/Spanky.NativeCore/src/lib.rs
- src/SpankyhoOptimizer/Services/AdaptiveProcessSampleMetricWindow.cs
- src/SpankyhoOptimizer/Services/RustNativeCore.AdaptiveProcessSampleMetricWindow.cs
- src/SpankyhoOptimizer/Services/AdaptivePowerRuntimeService.cs
- devtools/probe-adaptive-process-sample-metric-native.ps1

## Evidence
- .ai-state/LAST_RELEASE_CHECKPOINT.json
- .ai-state/release-17.114.0.log
- C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe
- Checkpoint desktop hash: {"sha256":"18D67FCDC65ECFACA54CA2836BC196F4A5FFF71E55A2E6E7E1C7648EA12DCBB4"}

## Freshness warnings
- Source version differs from released version; an automatic next-version bump is not a new verified build.
- Before every status claim, verify Source, VerifiedRelease and InstalledVersion with get-live-project-state.ps1 -AsJson.

History: .ai-state/resume-history.jsonl and SESSION_HISTORY.md. Read only when needed.
Use ai-workflow checkpoint with Summary, NextAction, Done, Pending and Evidence after each meaningful batch.
