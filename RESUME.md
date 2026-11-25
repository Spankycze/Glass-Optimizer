# RESUME - current work only

Updated UTC: 2026-11-25T21:07:00Z
Source: 17.148.0
Installed: 17.147.0+cd7ddac665b449c8e1603b4f43ae195a7e745064
Task:  | none

## Where work stopped
17.147.0 vydáno a nainstalováno: native-first service katalog, strict gate i read-back jsou ověřené.

## Exact next action
Pokračovat v NativeCore migraci ze Source 17.148.0; nejprve vybrat další měřitelný kandidáta.

## Completed
- Native-first service katalog s ABI 0x000D6700 a managed fallback je hotový.
- Strict release 17.147.0 prošel RELEASE_OK.
- Compact instalace, verze EXE/Core/RuntimeHost, HKLM i runtime ABI jsou ověřené.

## Pending

## Files
- native/Spanky.NativeCore/src/service_catalog.rs
- native/Spanky.NativeCore/src/lib.rs
- src/SpankyhoOptimizer/Services/RustNativeCore.cs
- src/SpankyhoOptimizer/Services/ServiceCatalogService.cs

## Evidence
- .ai-state\LAST_RELEASE_CHECKPOINT.json
- C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe
- C:\Users\spnka\AppData\Local\Temp\spanky-release-17.147.0-20261125.log
- Verified release: {"version":"17.147.0","releaseReport":null,"deploymentReport":null,"installer":"C:\\Users\\spnka\\Desktop\\Glass_Optimizer_Setup_Compact.exe","sha256":"B59D620A2CEAC94B7172207C0D1B11CC35B2A6DB2407FD35A68E355E3D030943","payloadVerified":true,"installedVersion":"17.147.0+cd7ddac665b449c8e1603b4f43ae195a7e745064","validationReport":null,"releaseLog":"C:\\Users\\spnka\\AppData\\Local\\Temp\\spanky-release-17.147.0-20261125.log","source":"successful-build-checkpoint-history"}

## Freshness warnings
- Source version differs from released version; an automatic next-version bump is not a new verified build.
- Ignored 3 historical build-status entries; verify active versions with get-live-project-state.ps1 -AsJson.

History: .ai-state/resume-history.jsonl and SESSION_HISTORY.md. Read only when needed.
Use ai-workflow checkpoint with Summary, NextAction, Done, Pending and Evidence after each meaningful batch.
