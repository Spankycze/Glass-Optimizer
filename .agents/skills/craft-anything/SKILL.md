---
name: craft-anything
description: "Read-only inspection of authorized software artifacts: formats, dependencies and build comparison via local Craft Anything CLI. CZ: rozbor binárky, porovnání buildů."
---

# Craft Anything CLI
- Windows CLI: `$env:LOCALAPPDATA\SpankyInfrastructure\craft-anything\craft-anything-cli.exe`.
- Check `--version`, then `<command> --help` for the exact argument schema. Use triage for an authorized local fixture, source tree or build artifact, and use only the relevant built-in tools. Use a dedicated temporary .cany project outside the original source tree.
- Default to clean-room mode for third-party targets. For your own or explicitly authorized artifacts, use read-only inspection when requested. Never run target code or make device changes automatically; keep execution consent and tool restrictions intact.
- Preserve original files; report observed evidence separately from inference and unknowns. Use compact results rather than loading the full tool catalog. Do not start the GUI, MCP server, extra AI backend or rebuild agent unless explicitly required.
- Czech, Czech without diacritics, and misspelled requests are equivalent for intent routing; preserve original filenames, code, and quoted inputs.
