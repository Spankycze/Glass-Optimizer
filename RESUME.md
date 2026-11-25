# RESUME - current work only

Updated UTC: 2026-11-25T21:45:17Z
Source: 17.149.0
Installed: 17.148.0+a3db70120bcfc0f1be7b648f192cb0132e41382a
Task:  | none

## Where work stopped
17.148.0 vydáno a nainstalováno: native-first Windows Firewall, strict gate i read-back jsou ověřené.

## Exact next action
Pokračovat v NativeCore migraci ze Source 17.149.0; nejprve vybrat další měřitelný kandidáta.

## Completed
- Native-first firewall read/write s ABI 0x000D6800 a managed/netsh fallback je hotový.
- Strict release 17.148.0 prošel RELEASE_OK.
- Compact instalace, verze EXE/Core/RuntimeHost, HKLM i runtime ABI jsou ověřené.

## Pending

## Files
- native/Spanky.NativeCore/src/firewall.rs
- native/Spanky.NativeCore/src/lib.rs
- src/SpankyhoOptimizer/Services/RustNativeCore.cs
- src/SpankyhoOptimizer/Services/FirewallStateService.cs
- src/SpankyhoOptimizer/Services/CatalogService.Part02.cs

## Evidence
- .ai-state\LAST_RELEASE_CHECKPOINT.json
- C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe
- Verified release: {"version":"17.148.0","releaseReport":null,"deploymentReport":null,"installer":"C:\\Users\\spnka\\Desktop\\Glass_Optimizer_Setup_Compact.exe","sha256":"DDD7138FE4AE52ED608F8BCC4A02ECC368795F69EB30EBFA9F32C8B07422C6FC","payloadVerified":true,"installedVersion":"17.148.0+a3db70120bcfc0f1be7b648f192cb0132e41382a","validationReport":null,"releaseLog":null,"source":"successful-build-checkpoint-history"}

## Freshness warnings
- Source version differs from released version; an automatic next-version bump is not a new verified build.
- Ignored 3 historical build-status entries; verify active versions with get-live-project-state.ps1 -AsJson.

History: .ai-state/resume-history.jsonl and SESSION_HISTORY.md. Read only when needed.
Use ai-workflow checkpoint with Summary, NextAction, Done, Pending and Evidence after each meaningful batch.
