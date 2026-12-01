# Spankyho Optimizer Agent Rules

- MANDATORY freshness gate: before stating a version or resuming work, run `pwsh -NoProfile -File 'V:\ChatGPT Projects\Spankyho Optimizer\get-live-project-state.ps1' -AsJson` on Spankyvole. Source, verified release, and installed version are distinct; a historical Library/chat note, build-time `.ai-state/CURRENT_STATE.md`, or old C: project path can NEVER override live V: checks. When offline say 'not verified', not an old number.

- Work through normal ChatGPT + DC Remote; do not use Work mode.
- First run the live version gate on Spankyvole; then read AGENTS.md and `STATE.md` (since `17.173.0` it replaces RESUME.md, NEXT_CHAT_HANDOFF.md, WORK_PROGRESS.md, PROJECT_STATE.md, SESSION_HANDOFF.md, PROJECT_WIKI.md and PERFORMANCE_BASELINE.md — those files must not be recreated at the repo root). Generated snapshots live in `.ai-state/` and are context only, never active version authority.
- Use PROJECT_INDEX.json for code navigation before broad recursive scans.
- Use TASK_STATE.json / CHECKPOINT.json through ai-workflow.ps1 for multi-step work.
- Load only the skill relevant to the current task from skills/.
- For verbose commands use dc-smart.ps1 in Quiet mode by default.
- Keep ChatGPT/DC output tiny: never stream full build/test logs into chat; write them to disk and return only status + up to 8 important lines on failure.
- Prefer short operations and targeted reads; avoid long polling/streaming responses that can trigger ChatGPT stream recovery timeouts.
- Measure before optimizing; keep only measurable improvements.
- Prefer safe C#/.NET/native read paths over new PowerShell/WMI subprocesses when practical.
- Every mutation path needs timeout/cancellation/read-back/rollback where relevant.
- Validate significant changes with build-fast, targeted smoke and build-test.
- Record fresh measured runs in the `STATE.md` verification section, never in a new baseline file.
- Keep releases gated by build-release.ps1 and leave only the current Desktop installer.
