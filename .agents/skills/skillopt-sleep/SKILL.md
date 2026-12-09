---
name: skillopt-sleep
description: "Only for explicit skill optimization from reviewed tasks and validated results. CZ: optimalizuj skilly, pouč se z ověřených úloh."
---
# Microsoft SkillOpt
Use this skill when asked to improve skills or learn from previous coding tasks. Use the central installation, not another copy. Read the upstream documentation in the SkillOpt repository before running a cycle.

Windows executable: `%LOCALAPPDATA%\SpankyInfrastructure\SkillOpt\.venv\Scripts\skillopt-sleep.exe`.
Use `status --project <current project>` for status and `run --help` for supported options. For apps without a verified transcript adapter, supply a reviewed TaskRecord JSON file via `--tasks-file` and use `--backend handoff`. Select an explicit target skill with `--target-skill-path`. Handoff produces prompts and resumes with answers from the current app's model. Use fresh independent contexts for validation. Never claim improvements without actual tests. Preserve Rust skills, Czech responses and existing MCP integrations. Do not send secrets or unrelated project history to external models. Review staged proposals before adoption. Do not enable a paid fallback automatically.