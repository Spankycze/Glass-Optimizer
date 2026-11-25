# CURRENT_STATE - BUILD-TIME SNAPSHOT (NOT LIVE INSTALL STATUS)

Updated UTC: 2026-11-25T23:50:53.2985318Z
Build kind: release
Build outcome: OK
Built version: 17.153.0
Current source version: 17.154.0
Installed version observed at build checkpoint (may be stale after later installation): 17.152.0+382b3265ab3bf0dca2c4aa39dbcef8063376106a
Task:  | none

## Current work
Latest successful release checkpoint for v17.153.0.

## Exact next action
Continue from current source v17.154.0 and the latest user request.

## Build evidence
- BUILD_CHECKPOINT: V:\ChatGPT Projects\Spankyho Optimizer\.ai-state\BUILD_CHECKPOINT.json
- C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe
- Latest verified release: {"version":"17.153.0","releaseReport":null,"deploymentReport":null,"installer":"C:\\Users\\spnka\\Desktop\\Glass_Optimizer_Setup_Compact.exe","sha256":"66D9946FD5E285CD4738CB0891DB42285B182B77ECF7D1B11AC7B76F43D02F09","payloadVerified":true,"installedVersion":null,"validationReport":null,"releaseLog":null,"source":"successful-build-checkpoint-history"}

## Post-install verification
- Live gate 26. 11. 2026 00:51 +01: Source `17.154.0`, VerifiedRelease `17.153.0`,
  Installed `17.153.0.0`, installer SHA `66D9946FD5E285CD4738CB0891DB42285B182B77ECF7D1B11AC7B76F43D02F09`.
- Installer exit `0`; EXE/Core/RuntimeHost `17.153.0.0`, HKLM `17.153.0`.
- NativeCore SHA `A520AEF410CE59B104EFF400715CEB37B5924BEDE40AC7F04DB8B769F84E175C`
  (`880 640 B`) matches the source artifact.
- Installed `--powershell-status-cache-smoke` exit `0` at 00:52 +01.

## Continuity
- RESUME.md and .ai-state/RESUME_STATE.json refreshed automatically.
- .ai-state/build-checkpoint-history.jsonl contains the full build checkpoint history.
- This file is a BUILD-TIME snapshot, not a live installation report. Before claiming the current version, run get-live-project-state.ps1 -AsJson on Spankyvole.
- Never use historical Library/chat summaries or old C: project paths to determine active versions.