---
name: performance-engine
description: "Targeted tools for measured performance or repeated large-codebase searches; skip routine work. CZ: pomalý build, CPU/RAM, vyhledávání, plynulost UI."
---

# Performance Engine

Use the smallest useful tool, never run every profiler by default. Keep measurements local; no paid subagents, local embedding models, permanent daemons, uploads or global system changes. Do not touch RAM Guard or Spankyho Optimizer without separate explicit permission. Operate only in the exact authorized project root, not the drive, user home, or parent workspace. Respect ignore rules, exclude secrets, build outputs, caches, credentials, and unrelated projects. Read exact original code before editing.

## Search routing
- `rg` remains the default for literal/regex search, logs, configs, small projects and fresh unindexed worktrees. Never replace its executable or change existing integrations.
- `ast-grep run --lang rust --pattern 'let $A = $B;' <project>` is an example of structural source search. Select the actual language and pattern. Use read-only search first; no bulk rewrite without authorization and diff review.
- `tgrep --no-index -n <pattern> <project>` is a direct scan. For repeated queries in a large approved project, consider `tgrep index <project>` with a bounded external index buffer, only if measured index build/storage cost is justified. Check current help and index status, validate results against rg, refresh or fall back when stale. Never auto-start a persistent search server or index all projects.
- SIFS: if executable is available, `sifs search "query" --source <project> --mode bm25 --offline --limit 5`. Strictly lexical BM25, no model pull, hybrid/semantic mode, remote repository ingestion, daemon or auto-MCP install. Prefer rg for exact identifiers; SIFS for ranked code context. Skip if absent or offline search fails.

## Performance routing
- Hyperfine: measure comparable baseline and candidate commands using warmup and repeated runs; choose an isolated safe workload. Compare output correctness first; report timing variance and startup/compile conditions. Never repeat a destructive command or real paid requests.
- Samply: sampling CPU profiler on an approved test process only; check installed `samply record --help`. Do not profile the whole system or expose traces to remote services. Use when timing alone does not identify hotspots.
- Fast Anything and Rust Anything: follow their existing quality-tool-routing and project authorization rules. No extra autonomous agents or automatic port activation.
- Hotpath-rs 0.33.0: feature-gated Rust instrumentation per project, not a global runtime. Read local upstream guide at `%LOCALAPPDATA%/SpankyInfrastructure/performance-tools/hotpath-v0.33.0/setup.md`. Enable only for a requested profiling task, compile profiling on/off, remove or leave disabled after measurement. No cloud, Grafana, monitoring daemon or global dependency injection. Measure overhead. Do not use upstream setup commands blindly.
- Tracy 0.15.0: local GUI profiler at `%LOCALAPPDATA%/SpankyInfrastructure/performance-tools/tracy-v0.15.0/bin/tracy-profiler.exe`; only for requested frame-time/GPU/CPU investigations in an explicitly instrumented test application. Do not start its capture daemon or attach to arbitrary processes. Instrumentation is project-specific; keep off in regular releases.
- Zccache: installed optional alternative to sccache. Do not alter global RUSTC_WRAPPER, Cargo config, Defender exclusions, services, cloud cache or sccache. Evaluate a disposable project with per-process configuration and a separate local cache, compare cold/warm builds, then stop only the daemon started for that test. Switch a specific project only if measured benefit and compatible artifacts justify it.

Prefer existing CLI access rather than adding extra MCP processes. Reuse existing skills for deeper migration/security work. Report baseline, candidate, measurement and limitations; no speedup claims without data.
